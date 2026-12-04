"""Tests for make_racenet_fixtures.py. Run with: python3 -m unittest discover -s fixtures -p 'test_*.py'

They give the committed Scandia and Time Trial fixtures made-up real names and ids, save them the way the plugin's
"Save RaceNet data" setting does, and check what the script makes of them.
"""
import io, json, os, re, shutil, sys, tempfile, unittest
from contextlib import redirect_stdout

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_racenet_fixtures as tool

HERE = os.path.dirname(os.path.abspath(__file__))
FOLDERS = [os.path.join(HERE, 'rally-scandia-2026-10', 'racenet'), os.path.join(HERE, 'time-trial-bergsoytjonn-2026-10', 'racenet')]

# Placeholder -> a made-up real value, for every kind the script replaces.
def realistic(text):
    text = re.sub(r'\bRival(\d+)\b', lambda m: f'Speedy Gonzo {m.group(1)}', text)
    text = re.sub(r'\bPlayer(\d+)\b', lambda m: f'Speedy Gonzo {m.group(1)}', text)
    text = text.replace('"Driver"', '"Real Driver Name"')
    text = re.sub(r'\bplayer(\d+)\b', lambda m: f'9F3A{int(m.group(1)):04d}C2', text)
    text = text.replace('driverId', '9F3A7777C2')
    text = re.sub(r'(?<![\d.])1000000000(\d{3})(?![\d.])', lambda m: f'2533274{int(m.group(1)):09d}', text)
    text = re.sub(r'\bClub (\d\d)\b', lambda m: f'Gravel Gang {m.group(1)}', text)
    text = re.sub(r'(?<![\d.])100(\d\d)(?![\d.])', lambda m: f'7731{m.group(1)}', text)
    text = re.sub(r'\bchamp(\d+)\b', lambda m: f'ChRx{m.group(1)}', text)
    text = re.sub(r'\bevent(\d+)Stage(\d+)\b', lambda m: f'StQq{m.group(1)}x{m.group(2)}', text)
    text = re.sub(r'\bevent(\d+)\b', lambda m: f'EvZz{m.group(1)}', text)
    text = text.replace('eventScandia', 'EvZzScandia')
    text = re.sub(r'\blb(\d+)s(\d+)\b', lambda m: f'LbKk{m.group(1)}x{m.group(2)}', text)
    text = re.sub(r'\bscandiaSS(\d)\b', lambda m: f'LbKkScandia{m.group(1)}', text)
    text = text.replace('REDACTED', 'JOINME42').replace('https://example.invalid/avatar.jpg', 'https://cdn.example.com/u/42.jpg')
    text = text.replace('next-cursor', 'eyJyZWFsIjoxfQ').replace('previous-cursor', 'eyJyZWFsIjowfQ')
    text = text.replace('Sample WRC2 club', 'Run by Speedy Gonzo 01 for friends')
    return text

FAKE = re.compile(r'Speedy Gonzo|Real Driver Name|9F3A|2533274|Gravel Gang|7731\d\d|ChRx|StQq|EvZz|LbKk|JOINME42|cdn\.example\.com|eyJyZWFs')


def save(folders, saved, edit=None):
    """Writes the fixtures, made realistic, as the plugin's SavingTransport would."""
    os.makedirs(saved)
    lines = []
    n = 0
    for folder in folders:
        with open(os.path.join(folder, 'manifest.json'), encoding='utf-8') as f:
            manifest = json.load(f)
        for path, name in manifest.items():
            with open(os.path.join(folder, name), encoding='utf-8') as f:
                body = realistic(f.read())
            if edit:
                body = edit(name, body)
            if '/ghost?' in path:
                # Put back trace channels, as RaceNet sends them.
                b = json.loads(body)
                b['data']['player']['speed'] = [1.5] * 100
                body = json.dumps(b)
            n += 1
            file = f'{n:04d}.json'
            with open(os.path.join(saved, file), 'w', encoding='utf-8') as f:
                f.write(body)
            lines.append(json.dumps({'at': '2026-12-05T10:00:00+00:00', 'path': realistic(path), 'status': 200, 'file': file}))
    lines.append(json.dumps({'at': '2026-12-05T10:00:01+00:00', 'path': 'wrc2023Stats/leaderboard/98/21/1/friends?platform=0&MaxResultCount=20', 'status': 204, 'file': None}))
    with open(os.path.join(saved, 'requests.jsonl'), 'w', encoding='utf-8') as f:
        f.write('\n'.join(lines) + '\n')


def run(*args):
    out = io.StringIO()
    with redirect_stdout(out):
        try:
            tool.main(list(args))
            code = 0
        except SystemExit as e:
            code = e.code
    return code, out.getvalue()


class MakeRacenetFixturesTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.saved = os.path.join(self.tmp, 'saved')
        self.out = os.path.join(self.tmp, 'racenet')

    def tearDown(self):
        shutil.rmtree(self.tmp)

    def output(self):
        texts = {}
        for name in os.listdir(self.out):
            with open(os.path.join(self.out, name), encoding='utf-8') as f:
                texts[name] = f.read()
        return texts

    def test_no_made_up_real_value_is_left_anywhere(self):
        save(FOLDERS, self.saved)
        code, printed = run(self.saved, self.out)

        self.assertEqual(code, 0, printed)
        for name, text in self.output().items():
            self.assertIsNone(FAKE.search(text), f'{name}: {FAKE.search(text)}')

    def test_the_output_matches_the_committed_fixtures_but_for_the_placeholders(self):
        save(FOLDERS, self.saved)
        run(self.saved, self.out)
        manifest = json.loads(self.output()['manifest.json'])

        board = json.loads(self.output()[manifest[next(p for p in manifest if 'SortCumulative=false' in p)]])
        driver = [e for e in board['entries'] if e['playerEntry']]
        self.assertEqual([(e['displayName'], e['wrcPlayerId'], e['ssid']) for e in driver], [('Driver', 'driverId', '1000000000000')])
        self.assertTrue(all(re.fullmatch(r'Rival\d\d', e['displayName']) for e in board['entries'] if not e['playerEntry']))

        # Times, splits and order are untouched: compare every board's times with the committed one for the same file.
        with open(os.path.join(FOLDERS[0], 'ss1-board-stage.json'), encoding='utf-8') as f:
            committed = json.load(f)
        ours = json.loads(self.output()[manifest[next(p for p in manifest if 'SortCumulative=false' in p)]])
        self.assertEqual([e['time'] for e in committed['entries']], [e['time'] for e in ours['entries']])

        self.assertEqual(len(manifest), 112 + 3 + 1)
        self.assertEqual(self.output()[manifest['wrc2023Stats/leaderboard/98/21/1/friends?platform=0&MaxResultCount=20']].strip(), '{}')

    def test_one_person_keeps_one_placeholder_across_boards_splits_and_paths(self):
        save(FOLDERS, self.saved)
        run(self.saved, self.out)
        manifest = json.loads(self.output()['manifest.json'])

        for path, name in manifest.items():
            m = re.search(r'WrcPlayerId=(\w+)', path)
            if m:
                self.assertTrue(name.endswith(f'-{m.group(1)}.json'), (path, name))
                self.assertIn(m.group(1), [e['wrcPlayerId'] for f in self.output().values() if '"entries"' in f
                                           for e in json.loads(f)['entries']])

    def test_splits_answers_lose_their_trace_channels(self):
        save(FOLDERS, self.saved)
        run(self.saved, self.out)
        splits = [json.loads(t) for n, t in self.output().items() if n.startswith('splits-')]

        self.assertEqual(len(splits), 98)
        for s in splits:
            self.assertIsNone(s['data']['player']['speed'])
            self.assertTrue(s['data']['player']['performanceAnalysisMetadata']['sectorTimes'])

    def test_a_club_s_social_links_are_replaced(self):
        save(FOLDERS, self.saved, edit=lambda name, body: body.replace(
            '"socialMediaLinks": []', '"socialMediaLinks": [{"socialPlatform": 0, "url": "https://discord.gg/RealInvite"}]', 1)
             if name == 'club-10002.json' else body)
        code, printed = run(self.saved, self.out)

        self.assertEqual(code, 0, printed)
        club = json.loads(self.output()['club-10001.json'])
        self.assertEqual('https://example.invalid/club', club['socialMediaLinks'][0]['url'])
        self.assertFalse(any('RealInvite' in t for t in self.output().values()))

    def test_a_short_club_id_inside_a_longer_number_is_not_a_leak(self):
        # Seen on real data: club 40157 against "maxYPosition": -251.40157 in a splits answer.
        def edit(name, body):
            body = body.replace('773102', '40157')
            if name.startswith('ss2-splits-'):
                body = body.replace('"performanceAnalysisMetadata"', '"maxYPosition": -251.40157, "performanceAnalysisMetadata"', 1)
            return body
        save(FOLDERS, self.saved, edit=edit)
        code, printed = run(self.saved, self.out)

        self.assertEqual(code, 0, printed)

    def test_a_short_club_id_left_whole_is_still_a_leak(self):
        save(FOLDERS, self.saved, edit=lambda name, body: body.replace('773102', '40157').replace(
            '"CHAMPIONSHIP"', '"Club 40157 Cup"') if name == 'club-10002.json' else body.replace('773102', '40157'))
        code, printed = run(self.saved, self.out)

        self.assertEqual(code, 'nothing written')
        self.assertIn('40157', printed)

    def test_a_field_the_script_does_not_know_stops_it(self):
        save(FOLDERS, self.saved, edit=lambda name, body: body.replace('"clubName"', '"clubTagline": "x", "clubName"', 1)
             if name == 'club-10002.json' else body)
        code, printed = run(self.saved, self.out)

        self.assertEqual(code, 'nothing written')
        self.assertIn('clubTagline', printed)
        self.assertFalse(os.path.exists(self.out))

    def test_a_real_name_in_a_field_it_keeps_stops_it(self):
        save(FOLDERS, self.saved, edit=lambda name, body: body.replace('"CHAMPIONSHIP"', '"Speedy Gonzo 01 Cup"')
             if name == 'club-10002.json' else body)
        code, printed = run(self.saved, self.out)

        self.assertEqual(code, 'nothing written')
        self.assertIn('Speedy Gonzo 01', printed)
        self.assertFalse(os.path.exists(self.out))


if __name__ == '__main__':
    unittest.main()
