"""Turn a trimmed SimHub recording into a telemetry save, as the app writes one.

Usage: python3 make_telemetry_save.py <samples.csv.gz> <telemetry.txt.gz> [--from SECONDS] [--to SECONDS]

The app saves every packet the game sends to its `rivaltower` structure. Until a
drive is captured with the app, this makes the same packets from a recording that
trim_recording.py made: the samples from --from up to, not including, --to
recording seconds, or all of them.

- Line 1 is `# rivaltower v1`. Each line after it is one packet: the time in
  whole milliseconds, a space, the packet's bytes in lower-case hex. The time is
  the recording's, rounded up, as if the app had started with the recording.
- Where session_start_uid changes, a 12-byte `sess` packet with that uid comes
  first, at the same time as the update after it.
- Each sample becomes a 35-byte `sesu` packet. A sample that repeats the packet
  before it is left out, since the game sends each packet once.
- The recording holds the game's float32 values as text, so packing them as
  float32 again gives back the bytes the game sent.

The output is gzip with no file name or time in its header, so the same input
always gives the same bytes. It prints how many packets it wrote.
"""
import argparse, csv, gzip, io, math, struct

HEADER = struct.Struct('<4sQ')
UPDATE = struct.Struct('<4sQBBHHfffBf')


def packets(rows):
    """Yields (milliseconds, bytes) for each packet the samples stand for."""
    start = None
    last = None
    for row in rows:
        # Recording times carry float noise, such as 152.38301339999998. Round that away before rounding up.
        ms = math.ceil(round(float(row['recording_seconds']) * 1000, 3))
        if row['session_start_uid'] and row['session_start_uid'] != start:
            start = row['session_start_uid']
            yield ms, HEADER.pack(b'sess', int(start))
        if row['packet_uid'] == last:
            continue
        last = row['packet_uid']
        yield ms, UPDATE.pack(
            b'sesu', int(row['packet_uid']), int(row['game_mode']), int(row['stage_shakedown']),
            int(row['route_id']), int(row['vehicle_class_id']), float(row['stage_current_time']),
            float(row['stage_progress']), float(row['stage_previous_split_time']),
            int(row['stage_result_status']), float(row['stage_result_time']))


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument('recording')
    parser.add_argument('output')
    parser.add_argument('--from', dest='first', type=float, default=-math.inf)
    parser.add_argument('--to', dest='end', type=float, default=math.inf)
    args = parser.parse_args()

    with gzip.open(args.recording, 'rt', newline='') as f:
        rows = [r for r in csv.DictReader(f) if args.first <= float(r['recording_seconds']) < args.end]
    text = io.StringIO()
    text.write('# rivaltower v1\n')
    count = 0
    for ms, data in packets(rows):
        text.write(f'{ms} {data.hex()}\n')
        count += 1
    with open(args.output, 'wb') as out:
        with gzip.GzipFile(filename='', mode='wb', fileobj=out, compresslevel=9, mtime=0) as z:
            z.write(text.getvalue().encode('ascii'))
    print(f'{len(rows)} samples, {count} packets')


if __name__ == '__main__':
    main()
