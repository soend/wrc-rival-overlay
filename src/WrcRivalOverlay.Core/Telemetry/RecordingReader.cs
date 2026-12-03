using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;

namespace WrcRivalOverlay.Core.Telemetry
{
    /// <summary>A sample from a recording, with its time from the start of the recording.</summary>
    public sealed class RecordedSample
    {
        public RecordedSample(double recordingSeconds, TelemetrySample sample)
        {
            RecordingSeconds = recordingSeconds;
            Sample = sample;
        }

        public double RecordingSeconds { get; }

        public TelemetrySample Sample { get; }
    }

    /// <summary>
    /// Reads a recording trimmed by <c>fixtures/trim_recording.py</c>: a CSV with a header row and one sample per line.
    /// Columns are found by name, so extra columns and a different order are fine.
    /// </summary>
    public static class RecordingReader
    {
        /// <summary>Reads a <c>.csv</c> or <c>.csv.gz</c> file, one sample at a time.</summary>
        public static IEnumerable<RecordedSample> ReadFile(string path)
        {
            using (var file = File.OpenRead(path))
            using (var stream = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
                       ? new GZipStream(file, CompressionMode.Decompress)
                       : (Stream)file)
            using (var reader = new StreamReader(stream))
            {
                foreach (var sample in Read(reader))
                    yield return sample;
            }
        }

        /// <summary>Reads samples until the end of the text. A blank number reads as zero, a blank session id as null.</summary>
        public static IEnumerable<RecordedSample> Read(TextReader reader)
        {
            var header = reader.ReadLine();
            if (header == null)
                yield break;
            var columns = header.Split(',');
            var index = new Dictionary<string, int>();
            for (var i = 0; i < columns.Length; i++)
                index[columns[i].Trim()] = i;

            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0)
                    continue;
                var cells = line.Split(',');
                string? Cell(string name) =>
                    index.TryGetValue(name, out var i) && i < cells.Length && cells[i].Length > 0 ? cells[i] : null;
                double Number(string name) =>
                    Cell(name) is string text ? double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture) : 0;
                long? Id(string name) =>
                    Cell(name) is string text
                        ? long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : (long)Number(name)
                        : (long?)null;

                yield return new RecordedSample(Number("recording_seconds"), new TelemetrySample
                {
                    SessionStartUid = Id("session_start_uid"),
                    PacketUid = Id("packet_uid") ?? 0,
                    GameMode = (int)Number("game_mode"),
                    Shakedown = Number("stage_shakedown") != 0,
                    RouteId = (int)Number("route_id"),
                    VehicleClassId = (int)Number("vehicle_class_id"),
                    StageCurrentTime = Number("stage_current_time"),
                    StageProgress = Number("stage_progress"),
                    StagePreviousSplitTime = Number("stage_previous_split_time"),
                    StageResultStatus = (int)Number("stage_result_status"),
                    StageResultTime = Number("stage_result_time"),
                });
            }
        }
    }
}
