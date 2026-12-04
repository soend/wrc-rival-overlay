"""Turn RaceNet answers saved by the plugin into anonymized fixtures.

Usage: python3 make_racenet_fixtures.py <saved folder> <output racenet folder> [--allow TEXT ...]

<saved folder> is one folder under %LOCALAPPDATA%\\WrcRivalOverlay\\racenet-saves, written while the plugin's
"Save RaceNet data" setting was on. Its requests.jsonl lists every answer in order. For each path the last answer
is kept. The output folder gets one file per path and a manifest.json mapping each path to its file, which the
replay host and the tests read.

The repo is public, so as the spec's Fixtures section says, every player's display name, wrcPlayerId and ssid, the
club owner's avatar, and all club names, club ids, championship ids, event ids, stage ids and leaderboard ids are
replaced with placeholders. The Driver, the entry RaceNet marks playerEntry, is Driver and driverId. Everyone else is
RivalNN and playerNN with the same number, in order of first appearance. Clubs are Club NN with ids from 10001. The
club's join code, social media links and paging cursors are replaced, and the 5 Hz trace channels in splits answers are set to null.

Nothing is written unless two checks pass:
- No real value that was replaced appears anywhere in the output, in a body or a path. An id of digits only counts
  as a whole number, not inside a longer one. A short value can still turn up inside an unrelated word: after
  checking it by eye, pass it with --allow.
- Every string field is one the committed fixtures already have. A field RaceNet added since may hold a name, so it
  stops the run until the script is taught what to do with it.
"""
import json, os, re, sys

# String fields seen in the committed fixtures that hold no name or id. Keys made of digits are lookup tables, such
# as the route and vehicle names in wrc2023Stats/values.
SAFE_FIELDS = {
    'absoluteCloseDate', 'absoluteEndDate', 'absoluteOpenDate', 'absoluteStartDate', 'activeSince', 'clubCreatedAt',
    'differenceToFirst', 'duration', 'isUserAndOwnerFriends', 'lapTime', 'location', 'mapId', 'name',
    'relativeTimeUntilClose', 'relativeTimeUntilOpen', 'route', 'sectorTimes', 'serviceArea', 'splits', 'time',
    'timeAccumulated', 'timeOfDay', 'timePenalty', 'timeUntilEnd', 'timeUntilStart', 'totalActiveMemberships',
    'tyreCompondName', 'value', 'vehicle', 'vehicleClass', 'vehicleName', 'weatherAndSurface', 'weatherSeason',
    'imageCatalogueID',
}

# Fields this script replaces. After replacing, they hold placeholders only.
PLAYER_FIELDS = {'displayName', 'wrcPlayerId', 'ssid', 'ownerSSID', 'ownerDisplayName', 'creatorSSID',
                 'creatorDisplayName', 'playerName'}
REPLACED_FIELDS = PLAYER_FIELDS | {'clubID', 'clubName', 'clubDescription', 'accessCode', 'ownerProfileImageUrl',
                                   'championshipID', 'championshipIDs', 'leaderboardID', 'leaderboardId',
                                   'next', 'previous', 'url'}
# Checked by the leak check rather than replaced everywhere: see ID_PARENTS.
SAFE_FIELDS.add('id')

# Objects whose "id" is a club's own: a championship, its events and their stages. Other ids, such as the locations
# and car classes in wrc2023Stats/values, are the game's and stay.
ID_PARENTS = {
    'currentChampionship': lambda a, v: a.championship(v),
    'championship': lambda a, v: a.championship(v),
    'events': lambda a, v: a.event(v),
    'stages': lambda a, v: a.stage(v),
}

TIME_TRIAL_BOARD = re.compile(r'^TIME_TRIAL_R\d+_VC\d+_(DRY|WET)$')


class Placeholders:
    """Hands out one placeholder per real value, the same one every time it comes up."""

    def __init__(self):
        self.real = {}          # (kind, real value) -> placeholder
        self.counters = {}
        self.made = set()       # every placeholder handed out

    def get(self, kind, value, make):
        if value is None or value == '':
            return value
        key = (kind, value)
        if key not in self.real:
            self.counters[kind] = self.counters.get(kind, 0) + 1
            self.real[key] = make(self.counters[kind])
            self.made.add(self.real[key])
        return self.real[key]

    def keep(self, placeholder):
        self.made.add(placeholder)
        return placeholder


class Anonymizer:
    def __init__(self):
        self.p = Placeholders()
        self.people = {}        # any of ssid, wrcPlayerId, displayName -> person number, 0 for the Driver
        self.next_person = 0

    # ---- people

    def learn_people(self, bodies):
        """Numbers every person in order of first appearance, linking the ids found together in one entry."""
        def visit(o):
            if isinstance(o, dict):
                if 'wrcPlayerId' in o or ('ssid' in o and 'displayName' in o):
                    self.person([o.get('ssid'), o.get('wrcPlayerId'), o.get('displayName')], driver=o.get('playerEntry') is True)
                for ssid_key, name_key in (('ownerSSID', 'ownerDisplayName'), ('creatorSSID', 'creatorDisplayName')):
                    if ssid_key in o or name_key in o:
                        self.person([o.get(ssid_key), o.get(name_key)], driver=False)
                for v in o.values():
                    visit(v)
            elif isinstance(o, list):
                for v in o:
                    visit(v)
        # The Driver first, so a Driver who also owns a club is still the Driver.
        for body in bodies:
            self.visit_drivers(body)
        for body in bodies:
            visit(body)

    def visit_drivers(self, o):
        if isinstance(o, dict):
            if o.get('playerEntry') is True:
                self.person([o.get('ssid'), o.get('wrcPlayerId'), o.get('displayName')], driver=True)
            for v in o.values():
                self.visit_drivers(v)
        elif isinstance(o, list):
            for v in o:
                self.visit_drivers(v)

    def person(self, ids, driver):
        ids = [i for i in ids if i not in (None, '')]
        if not ids:
            return
        known = [self.people[i] for i in ids if i in self.people]
        if known:
            number = known[0]
        elif driver:
            number = 0
        else:
            self.next_person += 1
            number = self.next_person
        for i in ids:
            self.people.setdefault(i, number)

    def number(self, value):
        if value not in self.people:
            self.person([value], driver=False)
        return self.people[value]

    def player_name(self, value):
        if value in (None, ''):
            return value
        n = self.number(value)
        return self.p.keep('Driver' if n == 0 else f'Rival{n:02d}')

    def player_id(self, value):
        if value in (None, ''):
            return value
        n = self.number(value)
        return self.p.keep('driverId' if n == 0 else f'player{n:02d}')

    def player_ssid(self, value):
        if value in (None, ''):
            return value
        return self.p.keep(f'1{self.number(value):012d}')

    # ---- everything else

    def club_id(self, value):
        return self.p.get('club', str(value), lambda n: str(10000 + n))

    def club_name(self, club_id):
        return self.p.keep('Club ' + self.club_id(club_id)[-2:])

    def championship(self, value):
        return self.p.get('championship', value, lambda n: f'champ{n:02d}')

    def event(self, value):
        return self.p.get('event', value, lambda n: f'event{n:02d}')

    def stage(self, value):
        return self.p.get('stage', value, lambda n: f'stage{n:03d}')

    def leaderboard(self, value):
        if value is None or TIME_TRIAL_BOARD.match(value):
            return value
        return self.p.get('leaderboard', value, lambda n: f'lb{n:03d}')

    def cursor(self, value, which):
        return self.p.get(which, value, lambda n: f'{which}-cursor' if n == 1 else f'{which}-cursor-{n}')

    # ---- bodies

    def body(self, o, parent=None):
        """Replaces every name and id in a parsed answer, in place."""
        if isinstance(o, list):
            for v in o:
                self.body(v, parent)
            return
        if not isinstance(o, dict):
            return
        club = o.get('clubID')
        for key, value in list(o.items()):
            if key in ('displayName', 'ownerDisplayName', 'creatorDisplayName'):
                o[key] = self.player_name(value)
            elif key == 'wrcPlayerId':
                o[key] = self.player_id(value)
            elif key in ('ssid', 'ownerSSID', 'creatorSSID'):
                o[key] = self.player_ssid(value)
            elif key == 'playerName':
                o[key] = 'player'
            elif key == 'clubID':
                o[key] = self.club_id(value)
            elif key == 'clubName':
                o[key] = self.club_name(club) if club is not None else 'Club'
            elif key == 'clubDescription':
                o[key] = 'Sample club'
            elif key == 'accessCode':
                o[key] = 'REDACTED' if value else value
            elif key == 'ownerProfileImageUrl':
                o[key] = 'https://example.invalid/avatar.jpg' if value else value
            elif key == 'url':
                # A club's social media links, such as its Discord invite.
                o[key] = 'https://example.invalid/club' if value else value
            elif key == 'championshipID':
                o[key] = self.championship(value)
            elif key == 'championshipIDs':
                o[key] = [self.championship(v) for v in value or []]
            elif key in ('leaderboardID', 'leaderboardId'):
                o[key] = self.leaderboard(value)
            elif key in ('next', 'previous') and isinstance(value, str):
                o[key] = self.cursor(value, key)
            elif key == 'id' and isinstance(value, str) and parent in ID_PARENTS:
                o[key] = ID_PARENTS[parent](self, value)
            elif key == 'player' and isinstance(value, dict) and parent == 'data':
                # Splits answers: the 5 Hz trace channels, about 400 KB, set to null as the API does for unsent ones.
                for channel, data in value.items():
                    if isinstance(data, list):
                        value[channel] = None
                self.body(value, key)
            else:
                self.body(value, key)

    def path(self, path):
        """Replaces the ids in a request path with the same placeholders as the bodies."""
        m = re.match(r'^wrc2023clubs/([^/?]+)(.*)$', path)
        if m and m.group(1) != 'memberships':
            rest = m.group(2)
            board = re.match(r'^/leaderboard/([^/?]+)(.*)$', rest)
            if board:
                rest = '/leaderboard/' + self.leaderboard(board.group(1)) + board.group(2)
            path = 'wrc2023clubs/' + self.club_id(m.group(1)) + rest

        def query(m):
            key, value = m.group(1), m.group(2)
            if key == 'LeaderboardId':
                value = self.leaderboard(value)
            elif key == 'WrcPlayerId':
                value = self.player_id(value)
            elif key.lower() in ('next', 'cursor', 'previous'):
                value = self.cursor(value, 'previous' if key.lower() == 'previous' else 'next')
            return f'{key}={value}'
        return re.sub(r'(?<=[?&])([A-Za-z]+)=([^&]*)', query, path)


def file_name(path):
    m = re.match(r'^wrc2023clubs/memberships/', path)
    if m:
        return 'memberships.json'
    m = re.match(r'^wrc2023clubs/(\w+)/leaderboard/(\w+)\?SortCumulative=(true|false)', path)
    if m:
        return f'board-{m.group(2)}-{"overall" if m.group(3) == "true" else "stage"}.json'
    m = re.match(r'^wrc2023clubs/(\w+)\?', path)
    if m:
        return f'club-{m.group(1)}.json'
    m = re.match(r'^wrc2023Stats/performanceAnalysis/ghost\?LeaderboardId=(\w+)&WrcPlayerId=(\w+)', path)
    if m:
        return f'splits-{m.group(1)}-{m.group(2)}.json'
    if path == 'wrc2023Stats/values':
        return 'values.json'
    m = re.match(r'^wrc2023Stats/leaderboard/(\d+)/(\d+)/([01])(/friends)?\?', path)
    if m:
        return f'{"friends" if m.group(4) else "everyone"}-{m.group(1)}-{m.group(2)}-{"wet" if m.group(3) == "1" else "dry"}.json'
    return None


def appears(value, text):
    """True if value is in text. A value of digits only, such as a club id, counts only as a whole number, so club
    117 is not found in 1176.7477, 30.117Z or 01:43:117."""
    if value.isdigit():
        return re.search(r'(?<![\d.:])' + value + r'(?![\d.:])', text) is not None
    return value in text


def unknown_fields(o, found, key=None):
    if isinstance(o, dict):
        for k, v in o.items():
            unknown_fields(v, found, k)
    elif isinstance(o, list):
        for v in o:
            unknown_fields(v, found, key)
    elif isinstance(o, str) and key is not None and not key.isdigit() and key not in SAFE_FIELDS | REPLACED_FIELDS:
        found.add(key)


def main(argv):
    allow = set()
    args = []
    i = 0
    while i < len(argv):
        if argv[i] == '--allow':
            allow.add(argv[i + 1]); i += 2
        else:
            args.append(argv[i]); i += 1
    if len(args) != 2:
        sys.exit(__doc__)
    saved, out = args

    answers = {}
    with open(os.path.join(saved, 'requests.jsonl'), encoding='utf-8') as f:
        for line in f:
            r = json.loads(line)
            if r['status'] not in (200, 204):
                continue
            if r['file'] is None:
                body = {}
            else:
                with open(os.path.join(saved, r['file']), encoding='utf-8') as b:
                    body = json.load(b)
            answers[r['path']] = body
    if not answers:
        sys.exit('nothing saved in ' + saved)

    a = Anonymizer()
    a.learn_people(list(answers.values()))
    # Everything that names or identifies someone, before it is replaced, for the leak check.
    real = set()
    def collect(o, key=None, parent=None):
        if isinstance(o, dict):
            for k, v in o.items():
                if k == 'id' and parent in ID_PARENTS and isinstance(v, str):
                    real.add(v)
                collect(v, k, k)
        elif isinstance(o, list):
            for v in o:
                collect(v, key, parent)
        elif isinstance(o, (str, int)) and key in REPLACED_FIELDS and o not in (None, ''):
            text = str(o)
            if not TIME_TRIAL_BOARD.match(text):
                real.add(text)
    for body in answers.values():
        collect(body)
    real |= {k for k in a.people if isinstance(k, str)}

    files = {}
    for path, body in answers.items():
        a.body(body)
        new_path = a.path(path)
        name = file_name(new_path) or f'answer-{len(files) + 1:03d}.json'
        files[new_path] = (name, json.dumps(body, indent=1, ensure_ascii=False) + '\n')

    texts = [p for p in files] + [t for _, t in files.values()]
    placeholders = a.p.made | {'player', 'REDACTED', 'Sample club', 'https://example.invalid/avatar.jpg',
                               'https://example.invalid/club'}
    leaks = sorted(v for v in real - allow - placeholders if any(appears(v, t) for t in texts))
    unknown = set()
    for _, text in files.values():
        unknown_fields(json.loads(text), unknown)
    if leaks or unknown:
        if leaks:
            print('Real values still in the output:', ', '.join(leaks))
        if unknown:
            print('String fields the script does not know yet:', ', '.join(sorted(unknown)))
        sys.exit('nothing written')

    os.makedirs(out, exist_ok=True)
    manifest = {}
    for path, (name, text) in files.items():
        with open(os.path.join(out, name), 'w', encoding='utf-8', newline='\n') as f:
            f.write(text)
        manifest[path] = name
    with open(os.path.join(out, 'manifest.json'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(json.dumps(manifest, indent=1, ensure_ascii=False) + '\n')
    people = len({n for n in a.people.values()})
    print(f'{len(files)} answers written, {people} people anonymized')


if __name__ == '__main__':
    main(sys.argv[1:])
