using System.Text;
using VL.NBody.CUDA;

if (args.Length > 0 && args[0].Equals("--bench", StringComparison.OrdinalIgnoreCase))
{
    var counts = args.Length > 1
        ? args.Skip(1).Select(a => int.Parse(a, System.Globalization.CultureInfo.InvariantCulture)).ToArray()
        : new[] { 50_000, 100_000 };
    var steps = 120;
    var warmup = 20;

    var root = FindRepoRoot();
    var artifacts = Path.Combine(root, "artifacts");
    Directory.CreateDirectory(artifacts);
    var reportPath = Path.Combine(artifacts, "benchmark-report.txt");
    var sb = new StringBuilder();
    sb.AppendLine($"benchmark {DateTime.Now:O}");
    sb.AppendLine($"repo={root}");
    sb.AppendLine($"steps={steps} warmup={warmup}");
    sb.AppendLine();

    foreach (var n in counts)
    {
        sb.AppendLine($"--- N={n} ---");
        Console.WriteLine($"--- benchmark N={n} ---");
        try
        {
            var result = NBodyPhysicsValidation.RunBenchmark(n, steps, warmup);
            var text = NBodyPhysicsValidation.FormatBenchmark(result);
            sb.AppendLine(text);
            Console.WriteLine(text);
        }
        catch (Exception ex)
        {
            sb.AppendLine($"FAILED: {ex}");
            Console.WriteLine($"FAILED: {ex.Message}");
        }
        sb.AppendLine();
    }

    File.WriteAllText(reportPath, sb.ToString());
    Console.WriteLine($"Report: {reportPath}");
    Environment.Exit(0);
}

if (args.Length > 0 && args[0].Equals("--grid-stability", StringComparison.OrdinalIgnoreCase))
{
    var n = args.Length > 1
        ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture)
        : 50_000;
    var steps = args.Length > 2
        ? int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture)
        : 400;

    Console.WriteLine($"--- grid stability N={n} steps={steps} ---");
    var result = NBodyPhysicsValidation.RunGridStabilityCheck(n, steps);
    var text = NBodyPhysicsValidation.FormatGridStability(result);
    Console.WriteLine(text);

    var root = FindRepoRoot();
    var reportPath = Path.Combine(root, "artifacts", "grid-stability-report.txt");
    Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
    File.WriteAllText(reportPath, $"{DateTime.Now:O}{Environment.NewLine}{text}");
    Console.WriteLine($"Report: {reportPath}");
    Environment.Exit(result.Passed ? 0 : 1);
}

if (args.Length > 0 && args[0].Equals("--motion", StringComparison.OrdinalIgnoreCase))
{
    var n = args.Length > 1
        ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture)
        : 50_000;
    var steps = args.Length > 2
        ? int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture)
        : 200;

    Console.WriteLine($"--- motion check N={n} steps={steps} ---");
    var result = NBodyPhysicsValidation.RunMotionCheck(n, steps);
    var text = NBodyPhysicsValidation.FormatMotion(result);
    Console.WriteLine(text);

    var root = FindRepoRoot();
    var reportPath = Path.Combine(root, "artifacts", "motion-report.txt");
    Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
    File.WriteAllText(reportPath, $"{DateTime.Now:O}{Environment.NewLine}{text}");
    Console.WriteLine($"Report: {reportPath}");
    Environment.Exit(result.Passed ? 0 : 1);
}

const float durationSeconds = 10f;
var validateCounts = args.Length > 0
    ? args.Select(a => int.Parse(a, System.Globalization.CultureInfo.InvariantCulture)).ToArray()
    : new[] { 4096, 5000, 8192 };

var validateRoot = FindRepoRoot();
var validateArtifacts = Path.Combine(validateRoot, "artifacts");
Directory.CreateDirectory(validateArtifacts);
var validationReport = Path.Combine(validateArtifacts, "validation-report.txt");
var validationSb = new StringBuilder();
validationSb.AppendLine($"validation {DateTime.Now:O}");
validationSb.AppendLine($"repo={validateRoot}");
validationSb.AppendLine($"duration={durationSeconds}s COM drift limit={NBodyPhysicsValidation.MaxComDrift}");
validationSb.AppendLine();

var failed = false;
foreach (var n in validateCounts)
{
    validationSb.AppendLine($"--- gamma N={n} ---");
    Console.WriteLine($"--- gamma N={n} ({durationSeconds}s) ---");
    try
    {
        var result = NBodyPhysicsValidation.Run(n, "gamma", durationSeconds);
        var text = NBodyPhysicsValidation.Format(result);
        validationSb.AppendLine(text);
        Console.WriteLine(text);
        if (!result.Passed)
            failed = true;
    }
    catch (Exception ex)
    {
        failed = true;
        validationSb.AppendLine($"FAILED: {ex}");
        Console.WriteLine($"FAILED: {ex.Message}");
    }
    validationSb.AppendLine();
}

File.WriteAllText(validationReport, validationSb.ToString());
Console.WriteLine($"Report: {validationReport}");
Environment.Exit(failed ? 1 : 0);

static string FindRepoRoot()
{
    var dir = AppContext.BaseDirectory;
    while (!string.IsNullOrEmpty(dir))
    {
        if (Directory.Exists(Path.Combine(dir, "scripts")) && Directory.Exists(Path.Combine(dir, "src")))
            return dir;
        dir = Directory.GetParent(dir)?.FullName ?? "";
    }
    return AppContext.BaseDirectory;
}
