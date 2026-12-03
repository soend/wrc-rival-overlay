"""Cut a converted SimHub recording down to the channels the core reads.

Usage: python3 trim_recording.py <records.jsonl.gz> <samples.csv.gz>

The input is a converted SimHub records.jsonl.gz. Keeping the full records
preserves packet_uid and the SessionStart packet id from the packet headers.
"""
import csv, gzip, json, sys
src, dst = sys.argv[1], sys.argv[2]
cols = ['recording_seconds', 'session_start_uid', 'packet_uid', 'game_total_time',
        'game_mode', 'stage_shakedown', 'route_id', 'vehicle_class_id', 'stage_length',
        'stage_current_time', 'stage_current_distance', 'stage_progress',
        'stage_previous_split_time', 'stage_result_status', 'stage_result_time',
        'stage_result_time_penalty', 'vehicle_speed']
n = 0
with gzip.open(src, 'rt') as f, gzip.open(dst, 'wt', newline='') as out:
    w = csv.writer(out)
    w.writerow(cols)
    for line in f:
        r = json.loads(line)
        d = r['data']; u = d['SessionUpdate']; s = d.get('SessionStart') or {}
        row = {'recording_seconds': r['recording_seconds'],
               'session_start_uid': (s.get('header') or {}).get('packet_uid'),
               'packet_uid': u['header']['packet_uid'],
               'game_total_time': u['header']['game_total_time']}
        row.update({c: u.get(c) for c in cols if c not in row})
        w.writerow([row[c] for c in cols]); n += 1
print(n, 'rows')
