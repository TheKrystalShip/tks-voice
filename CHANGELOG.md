# Changelog

All notable changes to this project are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and versions follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0] - 2026-09-14

### Added

- A voice for a host, in two packages: `TheKrystalShip.Speech` carries the wire contract and the
  client, `TheKrystalShip.Speech.Engine` carries the socket server and the models behind it.
  Everything that names a product stays in the host that embeds them — configuration attributes,
  where degradation is reported, where the socket lives, and how long the models are held.
- Synthesis is registered rather than assumed. A host that answers only in text loads no
  synthesiser and reports nothing about speaking, and a surface that asks for one is answered
  `Unavailable`, which the protocol already defines as an absence rather than a failure.
- The speaking-rate bounds sit with the synthesiser that enforces them, so a host offering the
  setting takes its range from the same place and the two cannot disagree.
