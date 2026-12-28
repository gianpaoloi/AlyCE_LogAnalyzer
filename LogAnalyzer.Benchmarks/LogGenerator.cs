using System.Globalization;
using System.Text;
using LogAnalyzer.Services;

namespace LogAnalyzer.Benchmarks;

/// <summary>Builds deterministic synthetic logs of any size, shaped like the real ones (JSON lines with a realistic mix of messages).</summary>
public static class LogGenerator
{
    public const string SampleUser = "user42";

    /// <summary>The same mix every run: most lines are plain, some carry an IP, an e-mail, a host or a user name, a few are long exceptions.</summary>
    public static string Message(Random rnd, int i)
    {
        var kind = rnd.Next(100);
        var ms = rnd.Next(5000);
        return kind switch
        {
            < 45 => $"Processed request {i} in {ms}ms with status {200 + rnd.Next(3)}",
            < 60 => $"Connection from 10.{rnd.Next(4)}.{rnd.Next(255)}.{rnd.Next(255)} established, session {Guid.NewGuid():N}",
            < 72 => $"Notification sent to u{rnd.Next(500)}@corp.example about order {i}",
            < 82 => $"Connected to app-srv.example.test database DemoDatabase for customer acmegroup in {ms}ms",
            < 94 => $"User user{rnd.Next(300)} opened document {i} from 192.0.2.{rnd.Next(255)}",
            _ => "System.InvalidOperationException: Sequence contains no elements" +
                 $" at Demo.Orders.OrderService.Load(Int32 id) in C:\\src\\Orders\\OrderService.cs:line {rnd.Next(400)}" +
                 $" at Demo.Web.Controllers.OrdersController.Get(Int32 id) requested by user{rnd.Next(300)}@corp.example from 203.0.113.{rnd.Next(255)}" +
                 " --- End of inner exception stack trace ---",
        };
    }

    /// <summary>A line count → a file in the temp folder; reused when it already exists.</summary>
    public static string EnsureFile(int lines) => Ensure($"logs-{lines}.log", (n, _) => n >= lines);

    /// <summary>A size in MB → a file of about that size (the same line mix); reused when it already exists.</summary>
    public static string EnsureFileMb(int megabytes) =>
        Ensure($"logs-{megabytes}mb.log", (_, bytes) => bytes >= megabytes * 1024L * 1024L);

    private static string Ensure(string name, Func<int, long, bool> done)
    {
        var dir = Path.Combine(Path.GetTempPath(), "alyce-bench");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        if (File.Exists(path)) return path;

        var rnd = new Random(42);
        var start = new DateTime(2024, 5, 1, 10, 0, 0, DateTimeKind.Utc);
        var temp = path + ".tmp";
        using (var writer = new StreamWriter(temp, false, new UTF8Encoding(false), 1 << 20))
        {
            var sb = new StringBuilder();
            long bytes = 0;
            for (var i = 0; !done(i, bytes); i++)
            {
                sb.Clear();
                sb.Append("{\"time\":\"").Append(start.AddMilliseconds(i * 7L).ToString("O", CultureInfo.InvariantCulture))
                  .Append("\",\"level\":\"").Append(rnd.Next(100) < 90 ? "Information" : "Warning")
                  .Append("\",\"threadid\":\"").Append(rnd.Next(40))
                  .Append("\",\"environment\":\"env").Append(rnd.Next(20))
                  .Append("\",\"username\":\"user").Append(rnd.Next(300))
                  .Append("\",\"company\":\"co").Append(rnd.Next(50))
                  .Append("\",\"cid\":\"").Append(rnd.Next(1000))
                  .Append("\",\"logger\":\"Demo.Service").Append(rnd.Next(30))
                  .Append("\",\"message\":\"").Append(Message(rnd, i).Replace("\\", "\\\\").Replace("\"", "\\\""))
                  .Append("\"}");
                bytes += sb.Length + 2; // the content is ASCII
                writer.WriteLine(sb.ToString());
            }
        }

        File.Move(temp, path, overwrite: true);
        return path;
    }

    /// <summary>The documented example rules plus a few hundred user names, close to a real configuration.</summary>
    public static AnonymizerConfig Config(bool example)
    {
        if (!example) return AnonymizerConfig.Empty();

        var config = AnonymizerConfig.Example();
        for (var i = 0; i < 300; i += 3) config.Users.Add($"user{i}");
        return config;
    }
}
