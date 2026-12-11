# Build MEŽS

- Use .NET 10 SDK and Node.js 22 (CI baseline).
- From the repository root, run `npm install --prefix electron` when Electron dependencies are needed.
- Run `dotnet build Mezhs.sln -c Release --nologo`.
- Start the appropriate API and Web hosts as described in the [README](../../../README.md).
- Use explicit configuration paths for isolated tests.

## Console applications

Build the solution in the same configuration as the host. Console applications
use the `Mezhs.Console.*` project and directory naming convention. Executor
discovers sibling application output directories at the same relative path as
its own runtime. Keep normal per-project build outputs; do not merge them.

For deployment, publish each application into a sibling directory named after
its project, for example `release/Mezhs.Agent.Api/` and
`release/Mezhs.Console.Gotham/`. Keep its complete published output together.
The same PATH discovery code works in development and deployment. The
applications must already be built or installed; discovery does not build them.
