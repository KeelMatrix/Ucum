using Xunit;

namespace KeelMatrix.Ucum.Tests;

public sealed class AdmissionTests
{
    [Theory]
    [InlineData("", UcumErrorCode.InvalidCode)]
    [InlineData(" m", UcumErrorCode.InvalidCode)]
    [InlineData("m ", UcumErrorCode.InvalidCode)]
    [InlineData("m\u001f", UcumErrorCode.InvalidCode)]
    [InlineData("m\u007f", UcumErrorCode.InvalidCode)]
    [InlineData("µm", UcumErrorCode.InvalidCode)]
    [InlineData("m{a", UcumErrorCode.UnsupportedAnnotations)]
    [InlineData("m}", UcumErrorCode.UnsupportedAnnotations)]
    [InlineData("m31", UcumErrorCode.CodeLimitExceeded)]
    [InlineData("m-31", UcumErrorCode.CodeLimitExceeded)]
    [InlineData("(m/s)+31", UcumErrorCode.CodeLimitExceeded)]
    [InlineData("10*-31", UcumErrorCode.CodeLimitExceeded)]
    [InlineData("m(", UcumErrorCode.InvalidCode)]
    [InlineData("m)", UcumErrorCode.InvalidCode)]
    [InlineData("[m", UcumErrorCode.InvalidCode)]
    [InlineData("m]", UcumErrorCode.InvalidCode)]
    public void HostRejectsBeforeLookup(string code, UcumErrorCode error) => Assert.Equal(error, CodeLimits.Check(code));

    [Theory]
    [InlineData("m30")]
    [InlineData("m-30")]
    [InlineData("(m/s)30")]
    [InlineData("999999.m")]
    [InlineData("m/(9999.s)")]
    [InlineData("10*3")]
    [InlineData("[x(999.)]")]
    [InlineData("!~")]
    public void HostLeavesGrammarAndBracketInteriorsToCatalog(string code) => Assert.Null(CodeLimits.Check(code));

    [Fact]
    public void InclusiveTextAndDepthLimits()
    {
        Assert.Null(CodeLimits.Check(new string('m', 256)));
        Assert.Equal(UcumErrorCode.CodeLimitExceeded, CodeLimits.Check(new string('m', 257)));
        Assert.Null(CodeLimits.Check(new string('(', 10) + "m" + new string(')', 10)));
        Assert.Equal(UcumErrorCode.CodeLimitExceeded, CodeLimits.Check(new string('(', 11) + "m" + new string(')', 11)));
    }

    [Fact]
    public void ZeroFactorsAndAnnotationsFailBeforeEitherInputEntersTheCatalog()
    {
        using var session = UcumSession.Create();
        void RejectBoth(string code, UcumErrorCode expected)
        {
            var source = session.Compile(code, "m").Error;
            var target = session.Compile("m", code).Error;
            Assert.Equal(expected, source?.Code);
            Assert.Equal(expected, target?.Code);
            Assert.Equal(UcumInputRole.Source, source!.InputRole);
            Assert.Equal(UcumInputRole.Target, target!.InputRole);
        }
        foreach (var code in new[] { "0", "000", "0.m", "m.00", "m/0", "(0)", "m/(000.s)", "0.5.m" })
            RejectBoth(code, UcumErrorCode.InvalidCode);
        foreach (int length in new[] { 255, 256, 257, 258 })
        {
            string padding = new('m', length - 1);
            foreach (char brace in "{}")
            {
                RejectBoth(brace + padding, UcumErrorCode.UnsupportedAnnotations);
                RejectBoth(padding + brace, UcumErrorCode.UnsupportedAnnotations);
            }
        }
        RejectBoth(new string('m', 257), UcumErrorCode.CodeLimitExceeded);
        foreach (var code in new[] { "0002.m", "m/01", "m0", "10*0", "[mu_0]" })
            Assert.True(session.Compile(code, code).IsSuccess, code);
        for (int i = 5; i < 64; i++)
            Assert.Equal(UcumErrorCode.Incommensurable, session.Compile("m", "s").Error!.Code);
        Assert.Equal(UcumErrorCode.PlanLimitExceeded, session.Compile("m", "m").Error!.Code);
    }

    [Fact]
    public void ChemicalContextRequiresCompatibleDimensionsInBothDirections()
    {
        using var session = UcumSession.Create();
        foreach (var (left, right, compatible) in new[] {
            ("mmol/L", "mg/L", true), ("mmol/s", "mg/L", false), ("m", "mol", false),
            ("eq", "g", true), ("eq", "m", false), ("eq", "mol", true), ("eq/L", "mol", false),
            ("mol.g", "eq2", true), ("mol.g/s", "eq2", false),
            ("1/eq", "1/mol", true), ("1/eq", "s/mol", false)
        })
        {
            var expected = compatible ? UcumErrorCode.ContextRequired : UcumErrorCode.Incommensurable;
            Assert.Equal(expected, session.Compile(left, right).Error!.Code);
            Assert.Equal(expected, session.Compile(right, left).Error!.Code);
        }
        Assert.Equal(UcumErrorCode.UnsupportedUnit, session.Compile("dB", "mol").Error!.Code);
        Assert.Equal(UcumErrorCode.InvalidCode, session.Compile("eq", "notAUnit").Error!.Code);
    }

    [Fact]
    public void AdmissionRolesOrderAndUnsupportedFamilies()
    {
        using var session = UcumSession.Create();
        void Reject(string source, string target, UcumErrorCode code, UcumInputRole? role)
        {
            var result = session.Compile(source, target);
            Assert.Equal(code, result.Error!.Code);
            Assert.Equal(role, result.Error.InputRole);
            Assert.Throws<InvalidOperationException>(() => result.Value);
        }
        foreach (string code in new[] { "dB", "B", "Np", "mCel", "[IU]", "(Cel)", "dB[10.nV]" })
        {
            Reject(code, "1", UcumErrorCode.UnsupportedUnit, UcumInputRole.Source);
            Reject("1", code, UcumErrorCode.UnsupportedUnit, UcumInputRole.Target);
        }
        Reject("mg{creat}/dL", "g{creat}/L", UcumErrorCode.UnsupportedAnnotations, UcumInputRole.Source);
        Reject("mg{a}/g", "mg/g{a}", UcumErrorCode.UnsupportedAnnotations, UcumInputRole.Source);
        Reject("meter", "m", UcumErrorCode.InvalidCode, UcumInputRole.Source);
        Reject("degF", "Cel", UcumErrorCode.InvalidCode, UcumInputRole.Source);
        Reject(" mg", "g", UcumErrorCode.InvalidCode, UcumInputRole.Source);
        Reject("mg", "m", UcumErrorCode.Incommensurable, null);
        Reject("mmol", "mg", UcumErrorCode.ContextRequired, null);
        Reject("B", "notAUnit", UcumErrorCode.InvalidCode, UcumInputRole.Target);
        Reject("notAUnit", " ", UcumErrorCode.InvalidCode, UcumInputRole.Target);
    }

    [Fact]
    public void OnlyUnitsEnterPlansAndLookupFailuresConsumeOneAttempt()
    {
        // Supply non-units under ordinary test names, independently of the catalog's indexing strategy.
        var observed = new HashSet<string>();
        using var session = UcumSession.Initialize(default, (engine, phase) =>
        {
            if (phase != "initialized") return;
            engine.SetValue("observeSample", (Action<string>)(code => observed.Add(code)));
            engine.Execute("""
                const utils = ucumPkg.UcumLhcUtils.prototype;
                const lookup = utils.getSpecifiedUnit;
                const samples = new Map([
                    ["sampleObject", {}], ["sampleArray", []], ["sampleFunction", () => 1],
                    ["sampleString", "unit"], ["sampleNull", null], ["sampleDuck", {convertFrom() { return 1; }}]
                ]);
                utils.getSpecifiedUnit = function(code, ...args) {
                    if (!samples.has(code)) return lookup.call(this, code, ...args);
                    observeSample(code);
                    return {unit: samples.get(code), status: "valid", origString: code};
                };
                """);
        });
        var metre = session.Compile("m", "m").Value;
        int attempts = 1;
        void Invalid(string source, string target, UcumInputRole role)
        {
            var error = session.Compile(source, target).Error;
            Assert.Equal(UcumErrorCode.InvalidCode, error?.Code);
            Assert.Equal(role, error!.InputRole);
            attempts++;
        }
        foreach (string code in new[] { "sampleObject", "sampleArray", "sampleFunction", "sampleString", "sampleNull", "sampleDuck", "notAUnit" })
        {
            Invalid(code, "m", UcumInputRole.Source);
            Invalid("m", code, UcumInputRole.Target);
            Invalid(code, code, UcumInputRole.Source);
        }
        Invalid("dB", "sampleObject", UcumInputRole.Target);
        Invalid("sampleArray", "notAUnit", UcumInputRole.Source);
        var hostError = session.Compile("sampleFunction", "m{").Error;
        Assert.Equal(UcumErrorCode.UnsupportedAnnotations, hostError?.Code);
        Assert.Equal(UcumInputRole.Target, hostError!.InputRole);
        var acceleration = session.Compile("m/s2", "cm/s2").Value;
        attempts++;
        while (attempts < 64) Invalid("sampleObject", "m", UcumInputRole.Source);
        Assert.Equal(UcumErrorCode.PlanLimitExceeded, session.Compile("s", "s").Error!.Code);
        Assert.Same(metre, session.Compile("m", "m").Value);
        Assert.Same(acceleration, session.Compile("m/s2", "cm/s2").Value);
        Assert.Equal(1d, metre.Convert(1).Value);
        Assert.Equal(100d, acceleration.Convert(1).Value);
        Assert.Equal(6, observed.Count);
    }

    [Fact]
    public void AttemptsIncludeFailedRetriesAndExcludeHostRejectionsAndCacheHits()
    {
        using var session = UcumSession.Create();
        var plan = session.Compile("m", "cm").Value;
        for (int i = 1; i < 64; i++)
        {
            Assert.Same(plan, session.Compile("m", "cm").Value);
            Assert.Equal(UcumErrorCode.UnsupportedAnnotations, session.Compile("m{", "m").Error!.Code);
            Assert.Equal(UcumErrorCode.Incommensurable, session.Compile("m", "s").Error!.Code);
        }
        Assert.Equal(UcumErrorCode.PlanLimitExceeded, session.Compile("cm", "m").Error!.Code);
        Assert.Equal(UcumErrorCode.CodeLimitExceeded, session.Compile("m31", "cm").Error!.Code);
        Assert.Same(plan, session.Compile("m", "cm").Value);
    }

    [Fact]
    public void BatchIsBoundedOrderedAndAtomic()
    {
        using var session = UcumSession.Create();
        var plan = session.Compile("m", "cm").Value;
        Assert.Throws<ArgumentNullException>(() => session.Compile(null!, "m"));
        Assert.Throws<ArgumentNullException>(() => plan.ConvertBatch(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.ConvertBatch([], 0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.ConvertBatch([1], 1, int.MaxValue));
        Assert.Empty(plan.ConvertBatch([1], 1, 0).Value);
        Assert.Equal(1000, plan.ConvertBatch(new double[1000]).Value.Count);
        Assert.Equal(UcumErrorCode.BatchLimitExceeded, plan.ConvertBatch(new double[1001]).Error!.Code);
        double[] input = [double.NaN, -1, -0d, 1];
        var output = plan.ConvertBatch(input, 1, 3).Value;
        input[1] = 7;
        Assert.Equal(new[] { -100d, 0d, 100d }, output);
        Assert.Equal(0, BitConverter.DoubleToInt64Bits(output[1]));
        Assert.Throws<NotSupportedException>(() => ((IList<double>)output)[0] = 1);
        foreach (double invalid in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var preflight = plan.ConvertBatch([0, double.MaxValue, invalid], 1, 2);
            Assert.Equal(UcumErrorCode.InvalidNumber, preflight.Error!.Code);
            Assert.Equal(1, preflight.Error.ValueIndex);
            Assert.Throws<InvalidOperationException>(() => preflight.Value);
        }
        var overflow = plan.ConvertBatch([0, 1, double.MaxValue, double.MaxValue], 1, 3);
        Assert.Equal(UcumErrorCode.NonFiniteResult, overflow.Error!.Code);
        Assert.Equal(1, overflow.Error.ValueIndex);
        Assert.Equal(0d, session.Compile("cm", "m").Value.Convert(double.Epsilon).Value);
    }
}
