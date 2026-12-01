using System.Text.RegularExpressions;
using Jint;
using Jint.Constraints;
using Jint.Native;
using Jint.Runtime;

namespace KeelMatrix.Ucum;

/// <summary>Owns one offline UCUM interpreter and its admitted plans. Dispose after use.</summary>
public sealed class UcumSession : IDisposable
{
    private readonly OperationDeadlineConstraint deadline = new();
    private readonly Dictionary<(string Source, string Target), UcumPlan> plans = new();
    private Engine? engine;
    private JsValue? compiler;
    private JsValue? converter;
    private int attempts;
    private int busy;
    private bool faulted;
    private bool disposed;
    internal Action<Engine, string>? Boundary { private get; set; }

    private UcumSession() { }

    /// <summary>Loads the pinned NIH catalog under a ten-second cooperative deadline.</summary>
    /// <exception cref="OperationCanceledException">Initialization was canceled. The exception carries the supplied token.</exception>
    /// <exception cref="UcumInitializationException">The interpreter could not initialize. Inspect the typed
    /// <see cref="UcumInitializationException.Code"/>. Partial initialization is cleaned up.</exception>
    public static UcumSession Create(CancellationToken cancellationToken = default)
        => Initialize(cancellationToken, null);

    internal static UcumSession Initialize(CancellationToken token, Action<Engine, string>? boundary)
    {
        token.ThrowIfCancellationRequested();
        var session = new UcumSession { Boundary = boundary };
        bool ready = false;
        session.deadline.Begin(TimeSpan.FromSeconds(10), token);
        try
        {
            var runtime = new Engine(options =>
            {
                options.Constraint(session.deadline).LimitMemory(128_000_000).LimitRecursion(100).DisableStringCompilation();
                options.Constraints.RegexTimeout = TimeSpan.FromMilliseconds(100);
            });
            session.engine = runtime;
            session.Check("initialize");
            runtime.Execute("var console = {log(){}, warn(){}, error(){}, info(){}, debug(){}};");
            session.deadline.Check();
            runtime.Execute(ReadScript("ucum-lhc.min.js"));
            session.deadline.Check();
            var adapter = runtime.Evaluate(ReadScript("adapter.js")).AsObject();
            session.compiler = adapter.Get("compile");
            session.converter = adapter.Get("convert");
            session.Check("initialized");
            ready = true;
            return session;
        }
        catch (Exception ex) when (Recoverable(ex) && ex is not OperationCanceledException)
        {
            throw new UcumInitializationException(Classify(ex));
        }
        finally
        {
            session.deadline.End();
            if (!ready) session.Release();
        }
    }

    private static string ReadScript(string name)
    {
        using var stream = typeof(UcumSession).Assembly.GetManifestResourceStream("KeelMatrix.Ucum.Runtime." + name);
        using var reader = new StreamReader(stream ?? throw new InvalidOperationException());
        return reader.ReadToEnd();
    }

    /// <summary>Validates an exact pair and retains it for reuse. At most 64 new pairs can enter the catalog over the session lifetime. Host syntax rejections and cache hits consume no attempt.</summary>
    /// <exception cref="OperationCanceledException">Carries the supplied token. Cancellation before entry leaves the
    /// session usable. After entry, cancellation faults the session and invalidates all its plans. Create a new session
    /// and compile a new plan before retrying.</exception>
    /// <exception cref="ObjectDisposedException">The owning session was disposed.</exception>
    /// <exception cref="ArgumentNullException">A unit code is null.</exception>
    public UcumResult<UcumPlan> Compile(string sourceCode, string targetCode, CancellationToken cancellationToken = default)
        => Run(cancellationToken, () =>
        {
            if (sourceCode is null) throw new ArgumentNullException(nameof(sourceCode));
            if (targetCode is null) throw new ArgumentNullException(nameof(targetCode));
        }, () => CompilePair(sourceCode, targetCode));

    private UcumResult<UcumPlan> CompilePair(string source, string target)
    {
        if (CodeLimits.Check(source) is { } sourceError) return UcumResult<UcumPlan>.Fail(sourceError, UcumInputRole.Source);
        if (CodeLimits.Check(target) is { } targetError) return UcumResult<UcumPlan>.Fail(targetError, UcumInputRole.Target);
        if (plans.TryGetValue((source, target), out var cached)) return new(cached);
        if (attempts >= 64) return UcumResult<UcumPlan>.Fail(UcumErrorCode.PlanLimitExceeded);
        deadline.Check();
        attempts++;
        var result = engine!.Invoke(compiler!, JsValue.Undefined, new JsValue[] { source, target });
        if (!result.IsNumber())
        {
            var error = result.AsArray();
            var code = (UcumErrorCode)Enum.Parse(typeof(UcumErrorCode), error[0].AsString());
            UcumInputRole? role = error.Length == 2 ? (UcumInputRole)Enum.Parse(typeof(UcumInputRole), error[1].AsString()) : null;
            return UcumResult<UcumPlan>.Fail(code, role);
        }
        var plan = new UcumPlan(this, (int)result.AsNumber(), source, target);
        plans.Add((source, target), plan);
        return new(plan);
    }

    internal UcumResult<IReadOnlyList<double>> Convert(int id, double[] values, int offset, int count, CancellationToken token)
        => Run(token, () =>
        {
            if (values is null) throw new ArgumentNullException(nameof(values));
            if (offset < 0 || offset > values.Length) throw new ArgumentOutOfRangeException(nameof(offset));
            if (count < 0 || count > values.Length - offset) throw new ArgumentOutOfRangeException(nameof(count));
        }, () => ConvertSlice(id, values, offset, count));

    private UcumResult<IReadOnlyList<double>> ConvertSlice(int id, double[] values, int offset, int count)
    {
        if (count > 1000) return UcumResult<IReadOnlyList<double>>.Fail(UcumErrorCode.BatchLimitExceeded, UcumInputRole.Values);
        if (count == 0) return new(Array.Empty<double>());

        var input = new JsValue[count];
        for (int i = 0; i < count; ++i)
        {
            double value = values[offset + i];
            if (double.IsNaN(value) || double.IsInfinity(value))
                return UcumResult<IReadOnlyList<double>>.Fail(UcumErrorCode.InvalidNumber, UcumInputRole.Values, i);
            input[i] = value;
        }
        var array = new JsArray(engine!, input);
        deadline.Check();
        var result = engine!.Invoke(converter!, JsValue.Undefined, new JsValue[] { id, array });
        if (result.IsNumber())
            return UcumResult<IReadOnlyList<double>>.Fail(UcumErrorCode.NonFiniteResult, UcumInputRole.Values, (int)result.AsNumber());

        var output = new double[count];
        for (int i = 0; i < count; ++i) output[i] = array[(uint)i].AsNumber();
        return new(Array.AsReadOnly(output));
    }

    private UcumResult<T> Run<T>(CancellationToken token, Action validateArguments, Func<UcumResult<T>> work)
    {
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return UcumResult<T>.Fail(UcumErrorCode.SessionBusy);
        try
        {
            if (disposed) throw new ObjectDisposedException(nameof(UcumSession));
            if (faulted) return UcumResult<T>.Fail(UcumErrorCode.SessionFaulted);
            token.ThrowIfCancellationRequested();
            validateArguments();
            deadline.Begin(TimeSpan.FromSeconds(2), token);
            try
            {
                Check("entered");
                var result = work();
                Check("materialized");
                return result;
            }
            catch (Exception ex) when (Recoverable(ex))
            {
                faulted = true;
                Release();
                if (ex is OperationCanceledException) throw;
                return UcumResult<T>.Fail(Classify(ex));
            }
            finally { deadline.End(); }
        }
        finally { Volatile.Write(ref busy, 0); }
    }

    private void Check(string phase)
    {
        Boundary?.Invoke(engine!, phase);
        deadline.Check();
    }

    private static bool Recoverable(Exception ex)
        => ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException);

    private static UcumErrorCode Classify(Exception ex) => ex switch
    {
        RegexMatchTimeoutException or MemoryLimitExceededException or RecursionDepthOverflowException => UcumErrorCode.ResourceLimit,
        TimeoutException => UcumErrorCode.Timeout,
        _ => UcumErrorCode.EngineFailure
    };

    private void Release()
    {
        var runtime = engine;
        engine = null;
        compiler = converter = null;
        Boundary = null;
        plans.Clear();
        runtime?.Dispose();
    }

    /// <summary>Releases the interpreter and invalidates every plan. Throws if an operation is active.</summary>
    public void Dispose()
    {
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) throw new InvalidOperationException(nameof(UcumErrorCode.SessionBusy));
        try
        {
            disposed = true;
            Release();
        }
        finally { Volatile.Write(ref busy, 0); }
    }
}
