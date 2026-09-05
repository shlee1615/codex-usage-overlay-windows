# Contributing

Issues and pull requests are welcome.

## Development workflow

1. Make a focused change.
2. Rebuild with `build.ps1`.
3. Run `verify.ps1`.
4. Test expanded and compact layouts at multiple interface scales.
5. Describe user-visible changes in the pull request.

Please keep the application dependency-free unless a new dependency has a clear maintenance and security benefit.

## Privacy rules

Do not commit or upload real Codex session files, authentication data, prompts, responses, or hidden reasoning. Use synthetic `token_count` events for tests, following the pattern already used by `verify.ps1`.

## Compatibility

When changing the Codex App Server protocol integration, verify behavior against the current official documentation and at least one current Codex installation. Prefer the stable API surface unless an experimental capability is essential and explicitly documented.
