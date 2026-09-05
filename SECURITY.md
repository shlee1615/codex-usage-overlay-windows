# Security policy

## Supported version

Security fixes are applied to the latest published release.

## Reporting a vulnerability

Use GitHub's private vulnerability-reporting feature when it is available for this repository. Otherwise, open a minimal issue that contains no credentials or private Codex data and ask the maintainers for a private contact channel.

Never attach any of the following to a public issue:

- Files from `%USERPROFILE%\.codex\sessions`
- Codex authentication files or tokens
- API keys, cookies, or browser storage
- Complete prompts, responses, or hidden reasoning

A useful report normally needs only the overlay version, Windows version, Codex version, the visible error text, and reproducible steps. Redact usernames and absolute paths from screenshots and logs.

## Security boundaries

The overlay:

- Runs with the current user's privileges and does not request elevation
- Reads only local `token_count` session events for context usage
- Starts the local Codex App Server for account quota information
- Saves only UI preferences under `%USERPROFILE%\.codex`
- Does not contain telemetry or an update service

Published executables are currently unsigned. Verify release hashes or build from source if executable provenance is important to you.
