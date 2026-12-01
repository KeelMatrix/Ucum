namespace KeelMatrix.Ucum;

/// <summary>A reusable conversion bound to its owning session.</summary>
public sealed class UcumPlan
{
    private readonly UcumSession session;
    private readonly int id;

    internal UcumPlan(UcumSession session, int id, string sourceCode, string targetCode)
        => (this.session, this.id, SourceCode, TargetCode) = (session, id, sourceCode, targetCode);

    /// <summary>Gets the exact source code used to compile the plan.</summary>
    public string SourceCode { get; }
    /// <summary>Gets the exact target code used to compile the plan.</summary>
    public string TargetCode { get; }

    /// <summary>Converts one finite value.</summary>
    public UcumResult<double> Convert(double value, CancellationToken cancellationToken = default)
    {
        var result = session.Convert(id, new[] { value }, 0, 1, cancellationToken);
        return result.IsSuccess ? new(result.Value[0]) : new(result.Error!);
    }

#pragma warning disable RS0026 // Both original signatures have disjoint required arities (1 and 3).
    /// <summary>Converts up to 1,000 values in order. Keep the array unchanged during the call.</summary>
    public UcumResult<IReadOnlyList<double>> ConvertBatch(double[] values, CancellationToken cancellationToken = default)
        => session.Convert(id, values, 0, values?.Length ?? 0, cancellationToken);

    /// <summary>Converts a contiguous slice. Error indices start at zero within the slice.</summary>
    public UcumResult<IReadOnlyList<double>> ConvertBatch(double[] values, int offset, int count, CancellationToken cancellationToken = default)
        => session.Convert(id, values, offset, count, cancellationToken);
#pragma warning restore RS0026
}
