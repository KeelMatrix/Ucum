using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Jint;
using Jint.Native;
using Xunit;
using Xunit.Abstractions;

namespace KeelMatrix.Ucum.Tests;

public sealed class LifetimeTests(ITestOutputHelper output)
{
    [Fact]
    public async Task BusyCallsNeverQueueAndDisposeCanBeRetried()
    {
        using var session = UcumSession.Create();
        var plan = session.Compile("Cel", "K").Value;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        session.Boundary = (_, phase) =>
        {
            if (phase == "entered")
            {
                entered.Set();
                Assert.True(release.Wait(TimeSpan.FromSeconds(1)));
            }
        };
        var owner = Task.Run(() => plan.Convert(0));
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(1)));
            Assert.Equal(UcumErrorCode.SessionBusy, plan.Convert(0, new CancellationToken(true)).Error!.Code);
            Assert.Equal(UcumErrorCode.SessionBusy, session.Compile("m", "s").Error!.Code);
            Assert.Equal("SessionBusy", Assert.Throws<InvalidOperationException>(session.Dispose).Message);
        }
        finally { release.Set(); }
        Assert.Equal(273.15, (await owner).Value);
        session.Dispose();
        session.Dispose();
        Assert.Throws<ObjectDisposedException>(() => plan.Convert(0));
    }

    [Fact]
    public void CancellationKeepsTheTokenAndOnlyFaultsAfterEntry()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var token = source.Token;
        Assert.Equal(token, Assert.Throws<OperationCanceledException>(() => UcumSession.Create(token)).CancellationToken);
        using var session = UcumSession.Create();
        Assert.Equal(token, Assert.Throws<OperationCanceledException>(() => session.Compile("m", "s", token)).CancellationToken);
        var plan = session.Compile("mg", "g").Value;
        using var active = new CancellationTokenSource();
        session.Boundary = (_, phase) => { if (phase == "materialized") active.Cancel(); };
        Assert.Equal(active.Token, Assert.Throws<OperationCanceledException>(() => plan.ConvertBatch([1, 2], active.Token)).CancellationToken);
        Assert.Equal(UcumErrorCode.SessionFaulted, plan.Convert(1, token).Error!.Code);
    }

    [Theory]
    [InlineData("initialize", false)]
    [InlineData("initialized", true)]
    public void PartialInitializationReleasesEngine(string phase, bool cancel)
    {
        WeakReference weak = FailedCreation(phase, cancel);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(weak.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference FailedCreation(string phase, bool cancel)
    {
        WeakReference? weak = null;
        using var source = new CancellationTokenSource();
        void AtBoundary(Engine engine, string at)
        {
            weak ??= new WeakReference(engine);
            if (at != phase) return;
            if (cancel) source.Cancel();
            else throw new InvalidOperationException("synthetic setup failure");
        }
        if (cancel)
            Assert.Equal(source.Token, Assert.Throws<OperationCanceledException>(() => UcumSession.Initialize(source.Token, AtBoundary)).CancellationToken);
        else
            Assert.Equal(UcumErrorCode.EngineFailure, Assert.Throws<UcumInitializationException>(() => UcumSession.Initialize(source.Token, AtBoundary)).Code);
        return weak!;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KeepingPlanAliveDoesNotRetainEngineAfterFaultOrDisposal(bool fault)
    {
        var (plan, engine) = RetainPlan(fault);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(engine.IsAlive);
        if (fault) Assert.Equal(UcumErrorCode.SessionFaulted, plan.Convert(1).Error!.Code);
        else Assert.Throws<ObjectDisposedException>(() => plan.Convert(1));
        GC.KeepAlive(plan);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (UcumPlan, WeakReference) RetainPlan(bool fault)
    {
        WeakReference? weak = null;
        var session = UcumSession.Initialize(default, (engine, _) => weak ??= new WeakReference(engine));
        var plan = session.Compile("m", "cm").Value;
        if (fault)
        {
            session.Boundary = (_, _) => throw new InvalidOperationException("fixture");
            Assert.Equal(UcumErrorCode.EngineFailure, plan.Convert(1).Error!.Code);
        }
        else session.Dispose();
        return (plan, weak!);
    }

    [Fact]
    public void TinyMaterializationStillChecksWholeOperationDeadline()
    {
        using var session = UcumSession.Create();
        var plan = session.Compile("m", "cm").Value;
        session.Boundary = (_, phase) =>
        {
            if (phase == "materialized") Thread.Sleep(TimeSpan.FromMilliseconds(2100));
        };
        Assert.Equal(UcumErrorCode.Timeout, plan.ConvertBatch([]).Error!.Code);
        Assert.Equal(UcumErrorCode.SessionFaulted, plan.Convert(0).Error!.Code);
    }

    [Theory]
    [InlineData("/unit/")]
    [InlineData("new RegExp('unit')")]
    public void BothRegexConstructionRoutesUseTheFiniteBudget(string trustedExpression)
    {
        TimeSpan observed = default;
        using var session = UcumSession.Create();
        var plan = session.Compile("g", "mg").Value;
        session.Boundary = (engine, _) =>
        {
            var expression = Assert.IsType<JsRegExp>(engine.Evaluate(trustedExpression));
            var regex = expression.Value;
            Assert.Equal(TimeSpan.FromMilliseconds(100), regex.MatchTimeout);
            Assert.Matches(regex, "unit");
            // Delay one ordinary match so the BCL runner observes its actual deadline.
            expression.Value = new DelayedMatch(regex);
            engine.SetValue("qualificationPattern", expression);
            try { engine.Evaluate("qualificationPattern.test('unit')"); }
            catch (RegexMatchTimeoutException ex)
            {
                observed = ex.MatchTimeout;
                throw;
            }
        };
        var failure = plan.Convert(0);
        Assert.Equal(TimeSpan.FromMilliseconds(100), observed);
        Assert.Equal(UcumErrorCode.ResourceLimit, failure.Error!.Code);
        Assert.Equal("ResourceLimit", Assert.Throws<InvalidOperationException>(() => failure.Value).Message);
        Assert.Equal(UcumErrorCode.SessionFaulted, plan.ConvertBatch([]).Error!.Code);
    }

    [Theory]
    [InlineData("/unit/g")]
    [InlineData("new RegExp('unit', 'g')")]
    public void OriginalMatcherChecksItsDeadlineDuringReplacement(string expression)
    {
        var (plan, engine) = QualifyOriginalMatcher(expression);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(engine.IsAlive);
        Assert.Equal(UcumErrorCode.SessionFaulted, plan.Convert(0).Error!.Code);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (UcumPlan, WeakReference) QualifyOriginalMatcher(string expression)
    {
        WeakReference? engineReference = null;
        var session = UcumSession.Initialize(default, (engine, _) => engineReference ??= new WeakReference(engine));
        var plan = session.Compile("g", "mg").Value;
        TimeSpan? thrownTimeout = null;
        session.Boundary = (engine, _) =>
        {
            // The BCL keeps one runner deadline across the two matches of Replace.
            // A test-only replacement callback lets that deadline pass between ordinary words.
            var pattern = Assert.IsType<JsRegExp>(engine.Evaluate(expression));
            Assert.Equal(TimeSpan.FromMilliseconds(100), pattern.Value.MatchTimeout);
            engine.SetValue("qualificationPattern", pattern);
            engine.SetValue("waitForDeadline", new Action(() => Thread.Sleep(160)));
            try { engine.Evaluate("'unit unit'.replace(qualificationPattern, () => { waitForDeadline(); return 'g'; })"); }
            catch (RegexMatchTimeoutException ex)
            {
                thrownTimeout = ex.MatchTimeout;
                throw;
            }
        };
        var result = plan.Convert(0);
        Assert.Equal(TimeSpan.FromMilliseconds(100), thrownTimeout);
        Assert.Equal(UcumErrorCode.ResourceLimit, result.Error!.Code);
        Assert.Null(result.Error.InputRole);
        Assert.Null(result.Error.ValueIndex);
        Assert.Equal("ResourceLimit", Assert.Throws<InvalidOperationException>(() => result.Value).Message);
        Assert.Equal(UcumErrorCode.SessionFaulted, session.Compile("m", "cm").Error!.Code);
        return (plan, engineReference!);
    }

    private sealed class DelayedMatch : Regex
    {
        internal DelayedMatch(Regex original) : base(original.ToString(), original.Options, original.MatchTimeout)
            => factory = new DelayedRunnerFactory();

        private sealed class DelayedRunnerFactory : RegexRunnerFactory
        {
            protected override RegexRunner CreateInstance() => new Runner();

            private sealed class Runner : RegexRunner
            {
                protected override void Scan(ReadOnlySpan<char> text)
                {
                    Thread.Sleep(150);
                    CheckTimeout();
                }
            }
        }
    }

    [Fact]
    public void InterpreterRecursionLimitFaultsTheSession()
    {
        using var session = UcumSession.Create();
        var plan = session.Compile("m", "cm").Value;
        session.Boundary = (engine, _) =>
            engine.Evaluate("function visit(n) { return n === 0 ? 0 : 1 + visit(n-1); } visit(105)");
        Assert.Equal(UcumErrorCode.ResourceLimit, plan.Convert(1).Error!.Code);
        Assert.Equal(UcumErrorCode.SessionFaulted, plan.Convert(1).Error!.Code);
    }

    [Fact]
    public void EmbeddedRuntimeExposesNoHostServicesAndMemoryFailureReleasesIt()
    {
        using var session = UcumSession.Create();
        var plan = session.Compile("g", "mg").Value;
        bool inspected = false;
        session.Boundary = (engine, _) =>
        {
            foreach (string name in new[] { "System", "importNamespace", "require", "process", "fetch", "XMLHttpRequest" })
                Assert.True(engine.GetValue(name).IsUndefined(), name);
            Assert.NotNull(engine.Constraints.Find<Jint.Constraints.MemoryLimitConstraint>());
            inspected = true;
            throw new Jint.Runtime.MemoryLimitExceededException("fixture diagnostic");
        };
        Assert.Equal(UcumErrorCode.ResourceLimit, plan.Convert(1).Error!.Code);
        Assert.True(inspected);
        Assert.Equal(UcumErrorCode.SessionFaulted, plan.Convert(1).Error!.Code);
    }

    [Fact]
    public void RepeatedSessionDisposalReleasesEachGraph()
    {
        var handles = new List<(UcumPlan, WeakReference)>();
        for (int i = 0; i < 5; i++)
        {
            handles.Add(RetainPlan(false));
            output.WriteLine($"Retained bytes after session {i + 1}: {GC.GetTotalMemory(true)}");
        }
        Assert.All(handles, pair => Assert.False(pair.Item2.IsAlive));
    }
}
