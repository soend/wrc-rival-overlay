# Fixtures

Each folder holds one recording from SimHub and, for most, the RaceNet responses that go with it. Its README says what was driven and what was checked.

## Turning a SimHub recording into samples.csv.gz

SimHub saves a recording as a `.shreplay` file. Cut it down to the channels the core reads with:

```
python3 fixtures/trim_recording.py <recording.shreplay> fixtures/<folder>/recording/samples.csv.gz
```

It keeps every sample and prints SimHub's metadata for the recording, the file's SHA-256 and the sample count. Put the SHA-256 and the count in the folder's README, so the fixture can be traced back to its recording.

A recording holds no player names or ids, so it needs no anonymizing.

## Turning a recording into a telemetry save

The app saves the game's packets with Save telemetry on, and the replay host and the tests read those saves. Until drives are captured with the app, make a save from a `samples.csv.gz` with:

```
python3 fixtures/make_telemetry_save.py fixtures/<folder>/recording/samples.csv.gz fixtures/<folder>/recording/telemetry.txt.gz [--from SECONDS] [--to SECONDS]
```

`--from` and `--to` keep the samples between two recording times, such as one stage's first sample and the next stage's. The same input always gives the same file.

## Turning saved RaceNet data into fixtures

Turn on "Save RaceNet data" under Advanced on the plugin's screen before driving, and "Open folder" shows where it goes. Each run of SimHub saves into its own folder. Turn one into fixtures with:

```
python3 fixtures/make_racenet_fixtures.py <saved folder> fixtures/<folder>/racenet
```

It keeps the last answer for each request and writes it with a `manifest.json`, which the replay host and the tests read. Every name and id is replaced as the spec's Fixtures section describes: the Driver is `Driver` and `driverId`, everyone else `Rival07` and `player07`, clubs `Club 01` and `10001`. Splits answers lose their trace data.

It writes nothing if a real name or id is still anywhere in the output, or if RaceNet sent a text field the script has not seen before. Both print what they found. A short real value can turn up inside an unrelated word: check it by eye, then pass it with `--allow`. A new field needs the script taught what it holds.

The script's tests run in CI: `python3 -m unittest discover -s fixtures -p 'test_*.py'`.
