# Agent instructions

Never perform any operation directly on the default branch (`master`). Work on a separate branch and submit changes through a pull request.

## Repository language

Write all repository content in English, including source code, comments, scripts, and documentation.

## Project versions

For each pull request, bump the version (`x.y.z`) of every project you modify.

- For a small fix, increment the patch number (`z`).
- For a behavior change, increment the minor number (`y`).

Every pull request must include at least a patch bump to `VersionPrefix` in `MemCheck.WebUI/MemCheck.WebUI.csproj`, even if the PR only changes documentation or other projects.
