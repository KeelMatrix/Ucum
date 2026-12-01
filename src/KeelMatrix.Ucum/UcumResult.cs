namespace KeelMatrix.Ucum;

/// <summary>A successful value or a bounded diagnostic.</summary>
public sealed class UcumResult<T>
{
    private readonly T value;

    internal UcumResult(T value) => this.value = value;

    internal UcumResult(UcumError error)
    {
        Error = error;
        value = default!;
    }

    /// <summary>Gets whether the operation produced a value.</summary>
    public bool IsSuccess => Error is null;

    /// <summary>Gets the result. Access on failure throws <see cref="InvalidOperationException"/>.</summary>
    public T Value => IsSuccess ? value : throw new InvalidOperationException(Error!.Code.ToString());

    /// <summary>Gets the diagnostic for a failed operation.</summary>
    public UcumError? Error { get; }

    internal static UcumResult<T> Fail(UcumErrorCode code, UcumInputRole? role = null, int? index = null)
        => new(new UcumError(code, role, index));
}

/// <summary>A diagnostic that carries no caller data or interpreter exception.</summary>
public sealed class UcumError
{
    internal UcumError(UcumErrorCode code, UcumInputRole? role, int? index)
        => (Code, InputRole, ValueIndex) = (code, role, index);

    /// <summary>Gets the stable failure category.</summary>
    public UcumErrorCode Code { get; }
    /// <summary>Gets the affected input, when applicable.</summary>
    public UcumInputRole? InputRole { get; }
    /// <summary>Gets the zero-based position relative to the supplied slice, when applicable.</summary>
    public int? ValueIndex { get; }
}

/// <summary>Identifies the input associated with a diagnostic.</summary>
public enum UcumInputRole
{
    /// <summary>The source unit expression.</summary>
    Source,
    /// <summary>The target unit expression.</summary>
    Target,
    /// <summary>The numeric input.</summary>
    Values
}

/// <summary>The failure categories for a session or conversion.</summary>
public enum UcumErrorCode
{
    /// <summary>The code is invalid or does not resolve to a catalog or computed unit. Integer factors must be positive.</summary>
    InvalidCode,
    /// <summary>The code exceeds a size, nesting, or exponent limit.</summary>
    CodeLimitExceeded,
    /// <summary>The code contains a brace, including in an overlength input.</summary>
    UnsupportedAnnotations,
    /// <summary>The unit uses an unsupported conversion function or arbitrary scale.</summary>
    UnsupportedUnit,
    /// <summary>The dimensions can be reconciled with molecular weight, charge or both.</summary>
    ContextRequired,
    /// <summary>The units have incompatible dimensions.</summary>
    Incommensurable,
    /// <summary>The session has used its 64 new-pair attempts. Create a new session.</summary>
    PlanLimitExceeded,
    /// <summary>The slice contains more than 1,000 values.</summary>
    BatchLimitExceeded,
    /// <summary>An input is not finite.</summary>
    InvalidNumber,
    /// <summary>The conversion produced a non-finite number.</summary>
    NonFiniteResult,
    /// <summary>Another caller owns the session.</summary>
    SessionBusy,
    /// <summary>A previous operation invalidated the session.</summary>
    SessionFaulted,
    /// <summary>The cooperative operation deadline expired.</summary>
    Timeout,
    /// <summary>An interpreter resource constraint interrupted the operation.</summary>
    ResourceLimit,
    /// <summary>The interpreter could not complete the operation.</summary>
    EngineFailure,
}

/// <summary>The session could not initialize its embedded converter.</summary>
public sealed class UcumInitializationException : Exception
{
    internal UcumInitializationException(UcumErrorCode code) : base(code.ToString()) => Code = code;

    /// <summary>Gets the cause of initialization failure.</summary>
    public UcumErrorCode Code { get; }
}
