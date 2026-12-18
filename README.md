# OAICLI

A .NET CLI that uses the OpenAI Chat Completions API (`gpt-4o`) to generate unit tests and XML documentation comments for C# code in the current solution.

[![License](https://img.shields.io/github/license/ktsu-dev/OAICLI.svg?label=License&logo=nuget)](LICENSE.md)
[![GitHub commit activity](https://img.shields.io/github/commit-activity/m/ktsu-dev/OAICLI?label=Commits&logo=github)](https://github.com/ktsu-dev/OAICLI/commits/main)
[![GitHub contributors](https://img.shields.io/github/contributors/ktsu-dev/OAICLI?label=Contributors&logo=github)](https://github.com/ktsu-dev/OAICLI/graphs/contributors)
[![GitHub Actions Workflow Status](https://img.shields.io/github/actions/workflow/status/ktsu-dev/OAICLI/dotnet.yml?branch=main&label=Build&logo=github)](https://github.com/ktsu-dev/OAICLI/actions)

## What it does

OAICLI scans the current `.sln` and `.csproj` files, gathers C# source files, and posts them to OpenAI along with a structured prompt and response schema. The model returns JSON containing a summary, file edits, and a commit message; the tool then displays the diff and (optionally) applies the changes.

| Command | Status | Purpose |
|---|---|---|
| `test` *(default)* | available | Generate MSTest unit tests for the current solution. |
| `document` | available | Add or improve XML doc comments on C# files. |
| `code-review` | stubbed | Source exists; the file-diff and atomic-write logic is currently commented out. |

## Tech

- Built on `ktsu.Sdk.App` (multi-targeted from netstandard2.0 through net10.0).
- CLI uses Spectre.Console.Cli for command and option parsing, plus Spectre's `Json` extension for rich console output.
- Calls the OpenAI HTTP API directly (`POST https://api.openai.com/v1/chat/completions`) — does not depend on any OpenAI SDK.
- The expected response schema is generated via `NJsonSchema`.
- Hard-codes the `gpt-4o` model.

## Auth

On first run the tool prompts for an OpenAI API key and stores it in the operating system's secret store via
`ktsu.CredentialCache` — Windows Credential Manager, macOS Keychain, or libsecret (Secret Service) on Linux.
Subsequent runs reuse the stored key.

A key saved by an earlier version, which kept it in plaintext in `ktsu.AppDataStorage`'s JSON file (typically
`%APPDATA%\ktsu\OAICLI` on Windows), is migrated into the secret store on the next run and blanked in the old
file. Nothing needs to be re-entered.

If no secret store is available — most often a Linux host with no Secret Service provider installed and unlocked,
which is common over SSH and in containers — the tool reports that and stops. It does not fall back to writing the
key to a plain file.

### CI and headless runs

Set `OPENAI_API_KEY` to supply the key without a secret store or a terminal, for example from a repository secret in
a GitHub Actions job. When it is set the tool uses it as-is: it does not read or write the secret store, does not
prompt, and never persists the key. Leave it unset to fall back to the stored key and, failing that, the prompt.
When there is no stored key and the console cannot prompt (a CI job, or piped or redirected stdin), the command exits
with status 1 and an error naming `OPENAI_API_KEY`.

## Installation

```bash
git clone <repo>
cd OAICLI
dotnet build
```

## Usage

```bash
# Generate tests for the current solution (default)
OAICLI

# Generate XML doc comments for the current solution
OAICLI document
```

The commands take no arguments or options. Each one sends the C# files it finds from the current
directory: `test` everything below the solution, `document` everything below the project. The
search for the solution and project stops at the repository root (the first folder holding `.git`),
and `test` refuses a solution that does not list the project, so a workspace solution above the
repository never sends unrelated code or gets a test project added to it. Extra
context files (`--context`), a file path, and accepting edits without a preview (`--force`) are not
supported yet; passing any of them is an error rather than being silently ignored.

## License

MIT — see `LICENSE.md`.
