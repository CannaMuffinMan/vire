# Contributing to Vire

Vire is a small programming language with a self-hosting native compiler. This repository is public. Contributions are welcome through GitHub issues and pull requests.

## How to claim an issue

1. Pick an open issue, preferably one labeled `help wanted` or `good first issue`.
2. Comment on the issue to claim it (for example: "I will work on this").
3. One contributor per issue. If someone already claimed it and is actively working, pick another issue.
4. You may point a Grok Bot at a claimed issue. The bot should work only on that issue, on a new branch, and open one pull request.

Do not start work on an issue that is already claimed unless the claimant has clearly abandoned it.

## Branches and pull requests

- Branch off `native-compiler` unless an issue says otherwise.
- Use a new branch of your own. Do not push to existing branches, rebase other people's branches, or force-push.
- Open one pull request per issue. Keep the change scoped to that issue.
- Do not touch in-flight integration work on `cursor/vire-4h-rollup` or the open stack that folds into it (including pull requests #172, #178, #176, and #158) unless a maintainer asks you to.
- Do not merge pull requests. Only maintainers merge.
- Maintainers review every pull request. Wait for that review before considering the work done.

## Merge bar

A pull request is not ready until all of the following hold:

- Fail-before / pass-after: if you are fixing a bug or tightening a check, show that the old behavior fails a test and the new behavior passes it.
- The full test suite passes with 0 skips: `dotnet test tests/Vire.Tests/Vire.Tests.csproj -c Release`.
- Where the change can affect the native compiler image, gen1 equals gen2 on repeated self-host checks (`tools/selfhost-check.sh` on Linux; the Windows native self-host scripts under `tools/`).
- Caps are never raised:
  - native arena 33554432
  - list 100000
  - steps 5000000
  - itemCap 1e6
  - gen1 PE size at most 999424 bytes
- Do not skip, delete, or weaken tests.
- Do not weaken the sandbox, path checks, or Defender-related proofs.

Linux or emulator results are not a substitute for Windows PE proof when the change touches native Windows behavior.

## Secrets and security

Do not put secrets, tokens, keys, or credentials in source, tests, fixtures, logs, or pull request text. Report vulnerabilities privately: see [SECURITY.md](SECURITY.md) (GitHub private vulnerability reporting). Do not open a public issue for a security report.

## Conduct

Be respectful. Disagreement is fine; personal attacks and hostility are not. Keep discussion on the work.

## Building and testing

See [README.md](README.md), [GUIDE.md](GUIDE.md), [docs/training/README.md](docs/training/README.md), and [docs/FAQ.md](docs/FAQ.md) for how to run Vire with Docker or the .NET 10 SDK. A typical check:

```text
dotnet build -c Release
dotnet test tests/Vire.Tests/Vire.Tests.csproj -c Release
```

Native self-host checks are described in [NATIVE-COMPILER.md](NATIVE-COMPILER.md) and [docs/native-clean-machine.md](docs/native-clean-machine.md).
