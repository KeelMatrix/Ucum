using System.Globalization;
using System.Reflection;
using System.Runtime.Versioning;
using System.Xml.Linq;
using Jint;
using Xunit;
using Xunit.Abstractions;

namespace KeelMatrix.Ucum.Tests;

public sealed class CorpusTests(ITestOutputHelper output)
{
    private static readonly string[] ExcludedUnits = """
        dB[10.nV]|iU|[APL'U]|[GPL'U]|[IU]|[IU]/d|[IU]/L|[IU]/mL|[MPL'U]|m[IU]/L|u[IU]/mL|[arb'U]|[iU]/mL|[bdsk'U]|dB[SPL]|[ka'U]|[knk'U]|[mclg'U]|[pH]|[todd'U]|m[iU]/mL|/[arb'U]|[iU]|[iU]/d|[iU]/h|u[iU]|/[iU]|[iU]/kg|[iU]/L|[iU]/min|dB
        """.Split('|');

    [Fact]
    public void FunctionalValidationIncludesEveryRowWithExplicitProfileExclusions()
    {
        var rows = Corpus().Element("validation")!.Elements("case").ToArray();
        Assert.Equal(530, rows.Length);
        foreach (var chunk in rows.Chunk(64))
        {
            using var session = UcumSession.Create();
            foreach (var row in chunk)
            {
                string code = (string)row.Attribute("unit")!;
                bool admitted = (bool)row.Attribute("valid")! && !code.Contains('{') && !code.Contains('}') && !ExcludedUnits.Contains(code);
                var result = session.Compile(code, code);
                Assert.True(admitted == result.IsSuccess, $"{row.Attribute("id")} {code}: {result.Error?.Code}");
            }
        }
    }

    [Fact]
    public void RetainedResultsMatchThePinnedScalarRouteExactly()
    {
        using var reference = new Engine(o => o.LimitMemory(128_000_000).LimitRecursion(100).TimeoutInterval(TimeSpan.FromSeconds(10)));
        using var stream = typeof(UcumSession).Assembly.GetManifestResourceStream("KeelMatrix.Ucum.Runtime.ucum-lhc.min.js")!;
        using var reader = new StreamReader(stream);
        reference.Execute("var console = { log(){} };");
        reference.Execute(reader.ReadToEnd());
        reference.Execute("var utils = ucumPkg.UcumLhcUtils.getInstance(); function scalar(f,n,t){const r=utils.convertUnitTo(f,n,t); if(r.status!=='succeeded') throw Error('Reference conversion failed'); return r.toVal;}");
        using var session = UcumSession.Create();
        void Compare(string source, string target, double[] numbers)
        {
            var plan = session.Compile(source, target).Value;
            var result = plan.ConvertBatch(numbers).Value;
            for (int i = 0; i < numbers.Length; ++i)
            {
                double expected = reference.Invoke("scalar", source, numbers[i], target).AsNumber();
                Assert.Equal(BitConverter.DoubleToInt64Bits(expected == 0 ? 0 : expected), BitConverter.DoubleToInt64Bits(result[i]));
            }
        }
        foreach (var (source, target) in new[] { ("Cel", "K"), ("[degF]", "Cel"), ("mmol/(8.h.kg)", "mol/(s.g)"), ("10*3/uL", "1/L"), ("mg", "g"), ("Cel", "Cel") })
            Compare(source, target, [-1e6, -40, 0, 1, 37, 98.6, 1e6]);
        var cases = Corpus().Element("conversion")!.Elements("case").ToArray();
        Assert.Equal(30, cases.Length);
        foreach (var row in cases)
        {
            string source = (string)row.Attribute("srcUnit")!, target = (string)row.Attribute("dstUnit")!;
            double input = (double)row.Attribute("value")!;
            Compare(source, target, [input]);
            // NIH publishes some rounded decimal outcomes. Use the precision of each XML literal.
            string literal = (string)row.Attribute("outcome")!;
            double expected = (double)row.Attribute("outcome")!;
            int dot = literal.IndexOf('.');
            int decimals = literal.Length - dot - 1;
            double tolerance = Math.Abs(expected) * 1e-12;
            if (!literal.Contains('e', StringComparison.OrdinalIgnoreCase))
            {
                if (dot < 0 && Math.Abs(expected) <= 1e9) tolerance = 0.5;
                if (dot >= 0 && decimals is >= 1 and <= 6) tolerance = 0.5 * Math.Pow(10, -decimals);
            }
            double actual = session.Compile(source, target).Value.Convert(input).Value;
            Assert.InRange(Math.Abs(actual - expected), 0, tolerance);
        }
        // Independent physical checks use decimal tolerances. The XML contains rounded display outcomes.
        Assert.InRange(session.Compile("[degF]", "Cel").Value.Convert(32).Value, -1e-12, 1e-12);
        Assert.InRange(session.Compile("[in_i]", "cm").Value.Convert(1).Value, 2.54 - 1e-14, 2.54 + 1e-14);
    }

    [Fact]
    public void RecordRuntimeAssetAndColdWarmCosts()
    {
        var tfm = typeof(UcumSession).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName;
        string? asset = Environment.GetEnvironmentVariable("UCUM_EXPECT_ASSET");
        if (asset != null) Assert.Equal(asset == "netstandard2.0" ? ".NETStandard,Version=v2.0" : ".NETCoreApp,Version=v8.0", tfm);
        string? host = Environment.GetEnvironmentVariable("UCUM_EXPECT_HOST");
        if (host != null) Assert.Equal(host, Environment.Version.Major.ToString(CultureInfo.InvariantCulture));
        long start = GC.GetAllocatedBytesForCurrentThread();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var session = UcumSession.Create();
        output.WriteLine($"Runtime {Environment.Version}, asset {tfm}, init {clock.Elapsed.TotalMilliseconds:F1} ms, {GC.GetAllocatedBytesForCurrentThread() - start} bytes");
        var plan = session.Compile("Cel", "K").Value;
        foreach (var count in new[] { 1, 1000 })
        {
            double[] numbers = new double[count];
            clock.Restart();
            start = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(count, plan.ConvertBatch(numbers).Value.Count);
            output.WriteLine($"Batch {count}: {clock.Elapsed.TotalMilliseconds:F2} ms, {GC.GetAllocatedBytesForCurrentThread() - start} bytes");
        }
    }

    private static XElement Corpus() => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UcumFunctionalTests.xml")).Root!;
}
