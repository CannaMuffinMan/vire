# Vire training

This curriculum teaches Vire from a first program through the compiler and production checks. Every lesson is hands-on. Run the examples. Then do the exercise at the end of the lesson.

Read [GUIDE.md](../../GUIDE.md) when you want the language manual. Read [FAQ.md](../FAQ.md) when a command or error is unclear. Report a vulnerability through [SECURITY.md](../../SECURITY.md).

## Before you start

1. Install the .NET 10 SDK.
2. Clone this repository and check out `native-compiler`.
3. From the repository root:

```text
dotnet build -c Release
dotnet run -c Release -- samples/hello.vire
```

That prints `hello from vire`.

The lessons use this interpreter command after a Release build:

```text
dotnet exec bin/Release/net10.0/vire.dll path/to/program.vire
```

On Windows the same commands work with `dotnet run`. A published interpreter is `vire` or `vire.exe`.

The program folder is the folder that holds the `.vire` file you pass on the command line. File builtins write under that folder's `data/` and `site/`.

## How to take the course

Work in order. Each lesson assumes the previous one. Keep a scratch folder for your own programs, or write files under `/tmp` while you experiment. Do not commit scratch `.vire` files unless a lesson asks you to change a tracked sample.

Each lesson has:

- the idea
- runnable examples
- a short exercise
- a check that the exercise worked

## 100-Level — Foundations

| Lesson | File | You will |
| --- | --- | --- |
| 101 | [vire-101.md](vire-101.md) | Build Vire and run a first `.vire` program |
| 102 | [vire-102.md](vire-102.md) | Use values, names, operators, and `say` |
| 103 | [vire-103.md](vire-103.md) | Branch, loop, and catch errors with `try` / `miss` |
| 104 | [vire-104.md](vire-104.md) | Write definitions, lists, maps, and text |
| 105 | [vire-105.md](vire-105.md) | Split a program with `use`, `need`, and the folder sandbox |

## 200-Level — Practical systems

| Lesson | File | You will |
| --- | --- | --- |
| 201 | [vire-201.md](vire-201.md) | Read and write files, JSON, and small data jobs |
| 202 | [vire-202.md](vire-202.md) | Serve HTTP with `listen` and a `route` definition |
| 203 | [vire-203.md](vire-203.md) | Build a CLI with `args`, `getenv`, and `halt` |
| 204 | [vire-204.md](vire-204.md) | Test, inspect, and debug a Vire program |
| 205 | [vire-205.md](vire-205.md) | Seal `VC2` bytecode and run it with `vire run` |

## 300-Level — Advanced, compiler, and production

| Lesson | File | You will |
| --- | --- | --- |
| 301 | [vire-301.md](vire-301.md) | Emit a Linux x86-64 ELF and a Windows x64 PE |
| 302 | [vire-302.md](vire-302.md) | Apply the sandbox, TLS, and crypto builtins |
| 303 | [vire-303.md](vire-303.md) | Follow the lexer, parser, semantic checks, and IR |
| 304 | [vire-304.md](vire-304.md) | Read the VM, native arena, and performance caps |
| 305 | [vire-305.md](vire-305.md) | Deploy, use the tooling, and contribute a change |

## After the course

- Language rules: [GUIDE.md](../../GUIDE.md)
- Native TLS: [docs/native-tls.md](../native-tls.md)
- Native DNS: [docs/native-dns.md](../native-dns.md)
- Native caps: [docs/native-limits.md](../native-limits.md)
- Clean-machine compile: [docs/native-clean-machine.md](../native-clean-machine.md)
- Contribution rules: [CONTRIBUTING.md](../../CONTRIBUTING.md)
