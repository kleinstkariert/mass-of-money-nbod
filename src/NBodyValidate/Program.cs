using System.Text;
using VL.NBody.CUDA;

const float durationSeconds = 10f;
var counts = args.Length > 0
    ? args.Select(a => int.Parse(a, System.Globalization.CultureInfo.InvariantCulture)).ToArray()
    : new[] { 4096, 5000, 8192 };

var root = FindRepoRoot();
var artifacts = Path.Combine(root, "artifacts");
Directory.CreateDirectory(artifacts);
var reportPath = Path.Combine(artifacts, "validation-report.txt");
var sb = new StringBuilder();
sb.AppendLine($"validation {DateTime.Now:O}");
sb.AppendLine($"repo={root}");
sb.AppendLine($"duration={durationSeconds}s COM drift limit={NBodyPhysicsValidation.MaxComDrift}");
sb.AppendLine();

var failed = false;
foreach (var n in counts)
{
    sb.AppendLine($"--- gamma N={n} ---");
    Console.WriteLine($"--- gamma N={n} ({durationSeconds}s) ---");
    try
    {
        var result = NBodyPhysicsValidation.Run(n, "gamma", durationSeconds);
        var text = NBodyPhysicsValidation.Format(result);
        sb.AppendLine(text);
        Console.WriteLine(text);
        if (!result.Passed)
            failed = true;
    }
    catch (Exception ex)
    {
        failed = true;
        sb.AppendLine($"FAILED: {ex}");
        Console.WriteLine($"FAILED: {ex.Message}");
    }
    sb.AppendLine();
}

File.WriteAllText(reportPath, sb.ToString());
Console.WriteLine($"Report: {reportPath}");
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
