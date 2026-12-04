"""Cut a SimHub recording of EA Sports WRC down to the channels the core reads.

Usage: python3 trim_recording.py <recording.shreplay> <samples.csv.gz>

The input is the .shreplay file SimHub saves. It prints SimHub's metadata for
the recording, the source's SHA-256 and the number of samples, for the
fixture's README.

A .shreplay is a zip. Inside, <game>\\<name>.telemetry.jsonidx indexes
<game>\\<name>.telemetry.json:

  jsonidx  a 5-byte header, then one 25-byte entry per sample: a flag byte,
           the record's offset in telemetry.json as an int64, 8 unused bytes,
           and the recording time in seconds as a double. Little-endian.
  json     at each offset, a flag byte, the length as an int32, then that many
           bytes of raw deflate holding the sample as JSON. SessionUpdate is the
           game's latest update packet and SessionStart its latest start packet,
           each with the packet header holding packet_uid.

Every sample is kept, including ones that repeat the previous packet.
"""
import csv, gzip, hashlib, json, struct, sys, zipfile, zlib

COLS = ['recording_seconds', 'session_start_uid', 'packet_uid', 'game_total_time',
        'game_mode', 'stage_shakedown', 'route_id', 'vehicle_class_id', 'stage_length',
        'stage_current_time', 'stage_current_distance', 'stage_progress',
        'stage_previous_split_time', 'stage_result_status', 'stage_result_time',
        'stage_result_time_penalty', 'vehicle_speed']

INDEX_HEADER = 5
INDEX_ENTRY = struct.Struct('<Bq8xd')
RECORD_HEADER = struct.Struct('<Bi')


def member(names, suffix):
    found = [n for n in names if n.endswith(suffix)]
    if len(found) != 1:
        sys.exit(f'expected one *{suffix} in the recording, found {len(found)}')
    return found[0]


def samples(path):
    """Yields (recording_seconds, sample) for every sample, in order."""
    with zipfile.ZipFile(path) as z:
        names = z.namelist()
        index = z.read(member(names, '.telemetry.jsonidx'))
        data = z.read(member(names, '.telemetry.json'))
    if (len(index) - INDEX_HEADER) % INDEX_ENTRY.size:
        sys.exit(f'the index is {len(index)} bytes, which is not a header and whole entries')
    for pos in range(INDEX_HEADER, len(index), INDEX_ENTRY.size):
        _, offset, seconds = INDEX_ENTRY.unpack_from(index, pos)
        _, length = RECORD_HEADER.unpack_from(data, offset)
        start = offset + RECORD_HEADER.size
        yield seconds, json.loads(zlib.decompress(data[start:start + length], -15))


def metadata(path):
    with zipfile.ZipFile(path) as z:
        return json.loads(z.read(member(z.namelist(), '.telemetry.json.metadata')).decode('utf-8-sig'))


def main(src, dst):
    n = 0
    with gzip.open(dst, 'wt', newline='') as out:
        w = csv.writer(out)
        w.writerow(COLS)
        for seconds, d in samples(src):
            u = d['SessionUpdate']; s = d.get('SessionStart') or {}
            row = {'recording_seconds': seconds,
                   'session_start_uid': (s.get('header') or {}).get('packet_uid'),
                   'packet_uid': u['header']['packet_uid'],
                   'game_total_time': u['header']['game_total_time']}
            row.update({c: u.get(c) for c in COLS if c not in row})
            w.writerow([row[c] for c in COLS]); n += 1
    with open(src, 'rb') as f:
        sha = hashlib.sha256(f.read()).hexdigest()
    print(json.dumps(metadata(src), indent=1, ensure_ascii=False))
    print('source SHA-256', sha)
    print(n, 'samples')


if __name__ == '__main__':
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2])
