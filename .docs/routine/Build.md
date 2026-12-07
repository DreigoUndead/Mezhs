# Build MEŽS

- Use .NET 10 SDK and Node.js 22 (CI baseline).
- From the repository root, run `npm install --prefix electron` when Electron dependencies are needed.
- Run `dotnet build Mezhs.sln -c Release --nologo`.
- Start the appropriate API and Web hosts as described in the [README](../../README.md).
- Use explicit configuration paths for isolated tests.
