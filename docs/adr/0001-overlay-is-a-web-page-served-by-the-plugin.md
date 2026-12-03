# The overlay is a web page served by our own SimHub plugin

Decided on 28 November 2026.

## Context

The overlay has to appear in Streamlabs Desktop as a browser source and be driven by SimHub. SimHub's usual answer is a Dash Studio overlay bound to plugin properties. RaceNet needs an authenticated call, which dashboard formulas cannot make, so a C# plugin is needed either way.

## Decision

The overlay is a hand-written HTML, CSS and JavaScript page with no build step. The plugin serves it on a local port and pushes the full overlay state to it as JSON whenever the state changes. The page only draws what it is sent.

All rally logic sits in a core library with no SimHub dependency: the RaceNet client, rival selection and gap calculation. The plugin is a thin shell that feeds telemetry into the core, holds settings and sign-in, and serves the page. A replay host runs the same core and page from a SimHub recording and saved RaceNet responses.

The RaceNet code is our own. aaronfang/Simhub-Plugin-RacenetReceiver is read for endpoints and sign-in handling, and none of its GPL-3.0 code is copied.

## Why

- A web page gives full control over layout and split animations, and can be opened in any browser.
- Dash Studio overlays have to be built in SimHub's visual editor on the gaming PC. A page can be written and reviewed from any machine.
- Keeping logic out of the page and out of the plugin shell lets it be tested against recordings without the game, SimHub or Windows.
- A pushed snapshot with a reconnecting page recovers by itself when Streamlabs starts before SimHub.

## Costs

- The overlay cannot be edited in Dash Studio, and nothing is published as SimHub properties. A wheel display or a second dashboard would need that added.
- The plugin opens a second local port next to SimHub's own 8888.
- We depend on RaceNet's unofficial API through our own client and must track its changes ourselves.
