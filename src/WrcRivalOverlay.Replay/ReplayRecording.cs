using WrcRivalOverlay.App.Logic;
using WrcRivalOverlay.Core.Telemetry;

namespace WrcRivalOverlay.Replay;

/// <summary>Reads what the replay host plays: a trimmed SimHub recording or a telemetry save from the app.</summary>
public static class ReplayRecording
{
    /// <summary>
    /// Reads the file as a telemetry save when its first line says so, and as a CSV recording otherwise, plain text or
    /// gzip either way. A save's first line is checked before this returns.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is a telemetry save of another version.</exception>
    public static IEnumerable<RecordedSample> Read(string path) =>
        TelemetrySaveFile.IsSave(path) ? FromSave(TelemetrySaveFile.ReadFile(path)) : RecordingReader.ReadFile(path);

    /// <summary>
    /// The samples the app makes of the saved packets, through the same decoder and assembler, timed from the start of
    /// the app. Packets the app would ignore are skipped.
    /// </summary>
    public static IEnumerable<RecordedSample> FromSave(IEnumerable<SavedPacket> packets)
    {
        var assembler = new TelemetryAssembler();
        foreach (var saved in packets)
        {
            if (PacketDecoder.Decode(saved.Bytes).Packet is { } packet && assembler.Add(packet) is { } sample)
                yield return new RecordedSample(saved.Milliseconds / 1000.0, sample);
        }
    }
}
