using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Jint;
using Jint.Constraints;
using Jint.Native;
using Jint.Runtime;
using Jint.Runtime.Interop;
using Xunit;
using Xunit.Abstractions;

namespace KeelMatrix.Ucum.Tests;

public sealed class InterpreterConstraintTests(ITestOutputHelper output)
{
    public enum Entry { Initialize, Compile, Single, Batch }
    public enum Limit { Cancellation, Deadline, Allocation }

    [Theory]
    [InlineData(Entry.Initialize)]
    [InlineData(Entry.Compile)]
    [InlineData(Entry.Single)]
    [InlineData(Entry.Batch)]
    public void AllocationBudgetIsPerEntryAndAllowsNormalResults(Entry entry)
    {
        using var work = new Workload(entry, Limit.Allocation, buffers: 80);
        using var session = UcumSession.Initialize(work.Token, work.Install);
        work.Armed = true;
        var plan = session.Compile("m", "cm", work.Token).Value;
        if (entry == Entry.Batch)
            Assert.Equal(new double[] { 100, 200, 300 }, plan.ConvertBatch([1, 2, 3], work.Token).Value);
        else
            Assert.Equal(200, plan.Convert(2, work.Token).Value);
        Assert.True(work.Completed);
        Assert.Same(plan, session.Compile("m", "cm").Value);
        Assert.Equal(300, plan.Convert(3).Value);
    }

    [Theory]
    [InlineData(Limit.Cancellation)]
    [InlineData(Limit.Deadline)]
    [InlineData(Limit.Allocation)]
    public void InitializationIsInterruptedInsideTheAdapter(Limit limit)
    {
        using var work = new Workload(Entry.Initialize, limit);
        UcumSession? published = null;
        work.Observe(() =>
        {
            if (limit == Limit.Cancellation)
            {
                var error = Assert.Throws<OperationCanceledException>(() => published = UcumSession.Initialize(work.Token, work.Install));
                Assert.Equal(work.Token, error.CancellationToken);
            }
            else
            {
                var error = Assert.Throws<UcumInitializationException>(() => published = UcumSession.Initialize(work.Token, work.Install));
                Assert.Equal(work.Code, error.Code);
                Assert.Null(error.InnerException);
            }
        });
        Assert.Null(published);
        work.VerifyInterruption(output);
        work.VerifyRelease();
    }

    [Theory]
    [InlineData(Entry.Compile, Limit.Cancellation)]
    [InlineData(Entry.Single, Limit.Cancellation)]
    [InlineData(Entry.Batch, Limit.Cancellation)]
    [InlineData(Entry.Compile, Limit.Deadline)]
    [InlineData(Entry.Single, Limit.Deadline)]
    [InlineData(Entry.Batch, Limit.Deadline)]
    [InlineData(Entry.Compile, Limit.Allocation)]
    [InlineData(Entry.Single, Limit.Allocation)]
    [InlineData(Entry.Batch, Limit.Allocation)]
    public void InterruptionInvalidatesAllPlans(Entry entry, Limit limit)
    {
        using var work = new Workload(entry, limit);
        using var session = UcumSession.Initialize(default, work.Install);
        var plan = session.Compile("m", "cm").Value;
        Assert.Equal(100, plan.Convert(1).Value);
        var other = session.Compile("kg", "g").Value;
        work.TrackHelpers(session);
        work.Armed = true;
        double[] values = [1, 2, 3];
        work.Observe(() =>
        {
            switch (entry)
            {
                case Entry.Compile: Check(() => session.Compile("g", "mg", work.Token)); break;
                case Entry.Single: Check(() => plan.Convert(2, work.Token)); break;
                case Entry.Batch: Check(() => plan.ConvertBatch(values, work.Token)); break;
            }
        });

        work.VerifyInterruption(output);
        Assert.Equal(new double[] { 1, 2, 3 }, values);
        Assert.Equal(UcumErrorCode.SessionFaulted, session.Compile("m", "cm").Error!.Code);
        Assert.Equal(UcumErrorCode.SessionFaulted, plan.Convert(1, work.Token).Error!.Code);
        Assert.Equal(UcumErrorCode.SessionFaulted, other.ConvertBatch([]).Error!.Code);
        work.VerifyRelease();
        session.Dispose();
        Assert.Throws<ObjectDisposedException>(() => session.Compile("m", "cm"));
        Assert.Throws<ObjectDisposedException>(() => plan.Convert(0));
        Assert.Throws<ObjectDisposedException>(() => other.ConvertBatch([]));

        void Check<T>(Func<UcumResult<T>> execute)
        {
            if (limit == Limit.Cancellation)
            {
                Assert.Equal(work.Token, Assert.Throws<OperationCanceledException>(() => execute()).CancellationToken);
                return;
            }
            var failure = execute();
            Assert.False(failure.IsSuccess);
            Assert.Equal(work.Code, failure.Error!.Code);
            Assert.Null(failure.Error.InputRole);
            Assert.Null(failure.Error.ValueIndex);
            Assert.Throws<InvalidOperationException>(() => failure.Value);
        }
    }

    private sealed class Workload(Entry entry, Limit limit, int buffers = 135) : IDisposable
    {
        private readonly CancellationTokenSource source = new();
        private readonly List<WeakReference> graph = [];
        private readonly List<WeakReference> units = [];
        private readonly Stopwatch operation = new();
        private readonly Stopwatch script = new();
        private Type? exception;
        private string? memoryMessage;
        private long initialBytes;
        private long allocated;
        private int steps;
        private bool catalogLoaded;
        private bool reachedHostCheck;

        internal bool Armed { get; set; } = entry == Entry.Initialize;
        internal bool Completed { get; private set; }
        internal CancellationToken Token => source.Token;
        internal UcumErrorCode Code => limit == Limit.Deadline ? UcumErrorCode.Timeout : UcumErrorCode.ResourceLimit;

        // Observe the original exception before the session translates it. Never keep the exception graph.
        internal void Observe(Action operationBody)
        {
            int thread = Environment.CurrentManagedThreadId;
            void OnThrow(object? sender, FirstChanceExceptionEventArgs args)
            {
                if (Environment.CurrentManagedThreadId != thread || !script.IsRunning || Completed) return;
                if (args.Exception is not (TimeoutException or OperationCanceledException or MemoryLimitExceededException)) return;
                script.Stop();
                operation.Stop();
                exception = args.Exception.GetType();
                allocated = GC.GetAllocatedBytesForCurrentThread() - initialBytes;
                if (args.Exception is MemoryLimitExceededException) memoryMessage = args.Exception.Message;
            }

            AppDomain.CurrentDomain.FirstChanceException += OnThrow;
            try
            {
                operation.Start();
                operationBody();
            }
            finally
            {
                AppDomain.CurrentDomain.FirstChanceException -= OnThrow;
            }
        }

        public void Dispose() => source.Dispose();

        // Install only in the test engine. Run the original NIH method first, inside the
        // session's own Evaluate/Invoke. For a batch the first row has already succeeded.
        internal void Install(Engine engine, string phase)
        {
            if (Armed && phase is "initialized" or "materialized") reachedHostCheck = true;
            if (phase != "initialize") return;
            graph.Add(new(engine));
            Assert.NotNull(engine.Constraints.Find<OperationDeadlineConstraint>());
            Assert.NotNull(engine.Constraints.Find<MemoryLimitConstraint>());
            engine.SetValue("catalogReady", new Action(() =>
            {
                // Spend part of the ten seconds in the bundle entry, before adapter evaluation.
                if (entry == Entry.Initialize && limit == Limit.Deadline) Thread.Sleep(5000);
                catalogLoaded = true;
            }));
            engine.SetValue("remember", new Action<JsValue>(unit => units.Add(new(unit))));
            engine.SetValue("armed", new Func<bool>(() => Armed));
            engine.SetValue("step", new ClrFunction(engine, "step", (_, _) => Step()));
            engine.SetValue("finish", new Action(() => Completed = true));
            engine.SetValue("resolveCall", entry switch { Entry.Initialize => 1, Entry.Compile => 2, _ => 0 });
            engine.SetValue("convertCall", entry switch { Entry.Single => 1, Entry.Batch => 2, _ => 0 });
            engine.SetValue("allocate", limit == Limit.Allocation);
            // The two separate entries together exceed the cap even in the success case.
            if (limit == Limit.Allocation)
                engine.Execute("for (let i = 0; i < 70; ++i) new ArrayBuffer(1000000);");
            engine.Execute("""
                function work() {
                    for (let i = 0; i < 400 && step(); ++i) {
                        if (allocate) new ArrayBuffer(1000000);
                        for (let j = 0; j < 256; ++j) { }
                    }
                    finish();
                }
                Object.defineProperty(globalThis, "ucumPkg", {
                    configurable: true,
                    set(pkg) {
                        Object.defineProperty(globalThis, "ucumPkg", {value: pkg});
                        catalogReady();
                        const utils = pkg.UcumLhcUtils.prototype;
                        const resolve = utils.getSpecifiedUnit;
                        utils.getSpecifiedUnit = function (...args) {
                            const result = resolve.apply(this, args);
                            remember(result.unit);
                            if (armed() && --resolveCall === 0) work();
                            return result;
                        };
                        if (convertCall) {
                            const metre = pkg.UcumLhcUtils.getInstance().getSpecifiedUnit("m", "validate", false).unit;
                            const units = Object.getPrototypeOf(metre);
                            const convert = units.convertFrom;
                            units.convertFrom = function (...args) {
                                const result = convert.apply(this, args);
                                if (armed() && --convertCall === 0) work();
                                return result;
                            };
                        }
                    }
                });
                """);
        }

        // ClrFunction lets the interpreter reach its own statement checkpoints. This
        // callback never throws, calls Check, resets a constraint or changes its budget.
        private bool Step()
        {
            if (++steps == 1)
            {
                initialBytes = GC.GetAllocatedBytesForCurrentThread();
                script.Start();
            }
            if (limit == Limit.Allocation) return steps <= buffers;
            if (limit == Limit.Cancellation)
            {
                if (steps == 2) source.Cancel();
                return steps <= 4;
            }
            Thread.Sleep(20);
            // Finite fallback even if enforcement disappears. A new ten-second
            // budget for the adapter would let its loop finish.
            return script.Elapsed < TimeSpan.FromSeconds(entry == Entry.Initialize ? 7 : 3);
        }

        internal void VerifyInterruption(ITestOutputHelper log)
        {
            log.WriteLine($"{entry} {exception?.Name}, steps {steps}, operation {operation.Elapsed}, loop {script.Elapsed}, bytes {allocated}");
            Assert.True(catalogLoaded);
            Assert.False(Completed);
            Assert.False(reachedHostCheck);
            Assert.True(steps > 0);
            switch (limit)
            {
                case Limit.Cancellation:
                    Assert.Equal(typeof(OperationCanceledException), exception);
                    Assert.Equal(2, steps);
                    break;
                case Limit.Deadline:
                    Assert.Equal(typeof(TimeoutException), exception);
                    var budget = TimeSpan.FromSeconds(entry == Entry.Initialize ? 10 : 2);
                    Assert.True(operation.Elapsed >= budget);
                    if (entry == Entry.Initialize) Assert.True(script.Elapsed < budget);
                    break;
                case Limit.Allocation:
                    Assert.Equal(typeof(MemoryLimitExceededException), exception);
                    Assert.EndsWith("limited to 128000000", memoryMessage);
                    log.WriteLine(memoryMessage);
                    // Setup also allocates in the same entry, especially for initialization.
                    Assert.InRange(steps, 81, buffers);
                    Assert.True(allocated >= (steps - 1) * 1_000_000L);
                    break;
            }
        }

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "compiler")]
        private static extern ref JsValue Compiler(UcumSession session);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "converter")]
        private static extern ref JsValue Converter(UcumSession session);

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void TrackHelpers(UcumSession session)
        {
            graph.Add(new(Compiler(session)));
            graph.Add(new(Converter(session)));
            Assert.All(graph, item => Assert.True(item.IsAlive));
        }

        internal void VerifyRelease()
        {
            Assert.NotEmpty(units);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.All(graph, item => Assert.False(item.IsAlive));
            Assert.All(units, item => Assert.False(item.IsAlive));
        }
    }
}
