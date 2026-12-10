using System.Globalization;

namespace WrcRivalOverlay.Replay;

/// <summary>Reads the command line: <c>replay &lt;recording&gt; &lt;fixtures folder&gt; [options]</c>.</summary>
public static class ReplayCommand
{
    public const string Usage = """
        Usage: replay <recording> <fixtures folder> [--port 8889] [--speed 1] [--from-stage n] [--account name]

          <recording>        A trimmed SimHub recording, .csv or .csv.gz, or a telemetry save from the
                             app, plain text or .gz.
          <fixtures folder>  Saved RaceNet responses with their manifest.json.
          --port             Port on 127.0.0.1, 1024 to 65535, or 0 for any free one. Default 8889.
          --speed            Times faster than recorded. Default 1.
          --from-stage       Start at the first sample of stage n, skipping the shakedown. Default: the whole recording.
          --account          The Driver's display name. Default: the name on the fixtures' boards.
        """;

    /// <summary>Throws <see cref="ArgumentException"/> with a message for the Driver when the arguments don't fit.</summary>
    public static ReplayOptions Parse(IReadOnlyList<string> args)
    {
        var paths = new List<string>();
        int port = 8889;
        double speed = 1;
        int? fromStage = null;
        string? account = null;

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                paths.Add(arg);
                continue;
            }
            if (i + 1 >= args.Count)
                throw new ArgumentException($"{arg} needs a value.");
            var value = args[++i];
            switch (arg)
            {
                case "--port":
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port != 0 && (port < 1024 || port > 65535))
                        throw new ArgumentException($"--port must be 0 or 1024 to 65535, not {value}.");
                    break;
                case "--speed":
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out speed) || !(speed > 0) || double.IsInfinity(speed))
                        throw new ArgumentException($"--speed must be a number above 0, not {value}.");
                    break;
                case "--from-stage":
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var stage) || stage < 1)
                        throw new ArgumentException($"--from-stage must be 1 or more, not {value}.");
                    fromStage = stage;
                    break;
                case "--account":
                    account = value;
                    break;
                default:
                    throw new ArgumentException($"Unknown option {arg}.");
            }
        }

        if (paths.Count != 2)
            throw new ArgumentException("Give a recording and a fixtures folder.");
        return new ReplayOptions(paths[0], paths[1]) { Port = port, Speed = speed, FromStage = fromStage, Account = account };
    }
}
