## v1.2.7 (patch)

Changes since v1.2.6:

- Report a failing Linux secret store as no secret store [patch] (Claude)

## v1.2.6 (patch)

Changes since v1.2.5:

- Don't copy an MSBuild property or a commented-out framework into the scaffolded test project [patch] (Claude)
- Wait up to 10 minutes for the OpenAI reply, and name the limit when it is hit [patch] (Claude)

## v1.2.5 (patch)

Changes since v1.2.4:

- Give the relative-paths test a solution that lists the Sample project [patch] (Claude)
- Stop project and solution discovery at the repository root, and refuse a solution that doesn't list the project [patch] (Claude)
- Assert the environment key is not written to the store in the non-interactive test (Claude)
- Cover MissingApiKeyException's remaining constructors (Claude)
- [patch] Name OPENAI_API_KEY when there is no key and the console cannot prompt (Claude)

## v1.2.4 (patch)

Changes since v1.2.3:

- [patch] Send request file paths relative to the solution or project (Claude)

## v1.2.3 (patch)

Changes since v1.2.2:

- Scaffold a .NET test project for a library that also targets .NET Framework [patch] (#106) (matt-edmondson)

## v1.2.2 (patch)

Changes since v1.2.1:

- Skip unreadable directories when collecting sources, and prune bin/obj/.git [patch] (#105) (matt-edmondson)
- Keep dotnet test working in solutions that don't select Microsoft.Testing.Platform [patch] (#107) (matt-edmondson)

## v1.2.1 (patch)

Changes since v1.2.0:

- Find src/\<Name\>/\<Name\>.csproj past an empty \<Name\>/ folder, and never pick a project above the solution [patch] (#96) (matt-edmondson)
- Send source characters to the model as themselves, not as \u escapes [patch] (#98) (matt-edmondson)
- Stop shipping CommandLineParser and Spectre.Console.Testing in the tool [patch] (#99) (matt-edmondson)
- Refuse to scaffold tests for a test project, instead of adding \<Project\>.Test.Test [patch] (#100) (matt-edmondson)

## v1.2.0 (minor)

Changes since v1.1.0:

- Keep oai test's scaffolded project on a framework MSTest 4 can run [patch] (#92) (matt-edmondson)
- Ask oai test for hand-written fakes and the scaffold's C# version [patch] (#91) (matt-edmondson)
- Let oai document run in a standalone project with no solution [patch] (#90) (matt-edmondson)
- Read the API key from OPENAI_API_KEY for CI and headless runs [minor] (#87) (matt-edmondson)
- Scaffold a test namespace and class that compile for any project name [patch] (matt-edmondson)
- Cover the test command's request building the instructions it sends (matt-edmondson)
- Make the oai test prompt ask for code that builds on MSTest 4 [patch] (matt-edmondson)
- Find and extend .slnx solutions in oai test and oai document [patch] (Claude)
- Generate the reply schema with the names the reply is read back with [patch] (Claude)
- Reject --context, --force and a file path instead of silently ignoring them [patch] (Claude)
- Drop the unused Spectre.Console.ImageSharp reference [patch] (Claude)
- Drop the unused Spectre.Console.ImageSharp reference [patch] (Claude)
- Scaffold the test project only after a successful request, and make it build [patch] (Claude)
- fix: mask the API key as it is typed at the first-run prompt [patch] (Claude)
- fix: find a project under src/ instead of crashing on a missing directory [patch] (Claude)
- fix: leave build output and generated sources out of document and test requests [patch] (Claude)
- fix: recognise a missing libsecret behind a TypeInitializationException [patch] (Claude)
- Move CI onto the shared ci-shared.yml pipeline (Claude)
- fix: report a non-JSON error body with its status instead of crashing [patch] (Claude)
- fix: register the generated test project so solution builds include it [patch] (Claude)
- fix: nest the response schema under response_format.json_schema [patch] (Claude)

## v1.1.13 (patch)

Changes since v1.1.12:

- Scaffold a test namespace and class that compile for any project name [patch] (matt-edmondson)

## v1.1.12 (patch)

Changes since v1.1.11:

- Cover the test command's request building the instructions it sends (matt-edmondson)
- Make the oai test prompt ask for code that builds on MSTest 4 [patch] (matt-edmondson)

## v1.1.11 (patch)

Changes since v1.1.10:

- Find and extend .slnx solutions in oai test and oai document [patch] (Claude)

## v1.1.10 (patch)

Changes since v1.1.9:

- Generate the reply schema with the names the reply is read back with [patch] (Claude)

## v1.1.9 (patch)

Changes since v1.1.8:

- Drop the unused Spectre.Console.ImageSharp reference [patch] (Claude)
- Scaffold the test project only after a successful request, and make it build [patch] (Claude)

## v1.1.8 (patch)

Changes since v1.1.7:

- Reject --context, --force and a file path instead of silently ignoring them [patch] (Claude)
- Drop the unused Spectre.Console.ImageSharp reference [patch] (Claude)

## v1.1.7 (patch)

Changes since v1.1.6:

- fix: mask the API key as it is typed at the first-run prompt [patch] (Claude)

## v1.1.6 (patch)

Changes since v1.1.5:

- fix: find a project under src/ instead of crashing on a missing directory [patch] (Claude)

## v1.1.5 (patch)

Changes since v1.1.4:

- fix: leave build output and generated sources out of document and test requests [patch] (Claude)

## v1.1.4 (patch)

Changes since v1.1.3:

- fix: recognise a missing libsecret behind a TypeInitializationException [patch] (Claude)

## v1.1.3 (patch)

Changes since v1.1.2:

- Move CI onto the shared ci-shared.yml pipeline (Claude)

## v1.1.2 (patch)

Changes since v1.1.1:

- fix: report a non-JSON error body with its status instead of crashing [patch] (Claude)

## v1.1.1 (patch)

Changes since v1.1.0:

- fix: register the generated test project so solution builds include it [patch] (Claude)
- fix: nest the response schema under response_format.json_schema [patch] (Claude)

## v1.1.0 (minor)

Changes since v1.0.0:

- refactor: fold the timeout into Describe's final arm (Claude)
- refactor: report rejections as HttpRequestException, not a bespoke type (Claude)
- test: cover RequestFailedException's constructors and the wrapped rejection (Claude)
- fix: exit non-zero when the OpenAI API rejects a request [patch] (Claude)
- test: cover the no-global-section branch and the setup path end to end [patch] (Claude)
- fix: insert the test project into a solution exactly once [patch] (Claude)
- test: cover the prompt loop and the legacy app data store (Claude)
- feat: keep the OpenAI API key in the OS secret store [minor] (Claude)

## v1.0.1 (patch)

Changes since v1.0.0:

- refactor: fold the timeout into Describe's final arm (Claude)
- refactor: report rejections as HttpRequestException, not a bespoke type (Claude)
- test: cover RequestFailedException's constructors and the wrapped rejection (Claude)
- fix: exit non-zero when the OpenAI API rejects a request [patch] (Claude)
- test: cover the no-global-section branch and the setup path end to end [patch] (Claude)
- fix: insert the test project into a solution exactly once [patch] (Claude)

## v1.0.0 (major)

- fix: bump ktsu.Extensions and ktsu.AppDataStorage off the leaked SourceLink (matt-edmondson)
- test: populate OAICLI.Test so discovery finds tests to run (matt-edmondson)
- fix: carry the response schema as JSON so a request can be serialized (matt-edmondson)
- Gate Dependabot auto-merge on CI actually being green (Claude)
- ci: adopt the consolidated .NET workflow [patch] (Claude)
- ci: make the SonarQube quality gate opt in [patch] (matt-edmondson)
- ci: adopt the unified dotnet workflow [patch] (matt-edmondson)
- chore: store icon.png in LFS as .gitattributes declares (matt-edmondson)
- docs: scope build badge to the default branch (matt-edmondson)
- docs: correct README, DESCRIPTION and TAGS metadata (matt-edmondson)
- Migrate to ktsu.Sdk 2.x layout and fix analyzer errors: modern SDK csproj format, CPM cleanup, Spectre.Console 0.57 API update, new file headers, LF endings [patch] (matt-edmondson)
- Sync .github\workflows\dotnet.yml (KtsuTools)
- Sync .runsettings (KtsuTools)
- Sync .editorconfig (KtsuTools)
- Sync .gitattributes (KtsuTools)
- Sync global.json (KtsuTools)
- Sync .github\workflows\dotnet.yml (KtsuTools)
- Update packages (matt-edmondson)
- Add TAGS.md with NuGet package tags (matt-edmondson)
- docs: replace placeholder README with usage and command reference (matt-edmondson)
- Sync .github\workflows\dotnet.yml (KtsuTools)
- Remove legacy build scripts (matt-edmondson)
- Remove .github\workflows\project.yml (matt-edmondson)
- Update .editorconfig, .gitignore, .gitattributes, .mailmap, .runsettings, and scripts/PSBuild.psm1 for configuration and script improvements (matt-edmondson)
- Update package references in OAICLI.csproj to latest versions (matt-edmondson)
- Remove Directory.Build.props and Directory.Build.targets files; add copyright headers to OAICLI source files. (matt-edmondson)
- Update project SDK references in OAICLI and OAICLI.Test to ktsu.Sdk.App and ktsu.Sdk.Test respectively (matt-edmondson)
- Add core functionality for API interaction and message handling (matt-edmondson)
- Update packages (matt-edmondson)
- Add LICENSE template (matt-edmondson)
- Rename OAICLI class to OAI and update references (matt-edmondson)
- Update README.md (matt-edmondson)
- Initial commit (matt-edmondson)

