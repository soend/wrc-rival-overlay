# Fixtures

Each folder holds one recording from SimHub and, for most, the RaceNet responses that go with it. Its README says what was driven and what was checked.

## Turning a SimHub recording into samples.csv.gz

SimHub saves a recording as a `.shreplay` file. Cut it down to the channels the core reads with:

```
python3 fixtures/trim_recording.py <recording.shreplay> fixtures/<folder>/recording/samples.csv.gz
```

It keeps every sample and prints SimHub's metadata for the recording, the file's SHA-256 and the sample count. Put the SHA-256 and the count in the folder's README, so the fixture can be traced back to its recording.

A recording holds no player names or ids, so it needs no anonymizing. RaceNet responses do: see the spec's Fixtures section before committing any.
