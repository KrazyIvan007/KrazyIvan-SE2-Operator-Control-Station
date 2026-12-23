# Autopilot descent checks

From the source root in PowerShell with the .NET 10 SDK installed, set $game to your installed Single Player Game2 directory. Run the following command.

    dotnet run --project Tests/Descent/Descent.csproj -c Release "-p:Game2Dir=$game"

The tests simulate connector release, angular noise on an inclined approach, braking in six orientations, rapid speed reductions and final descent at several speeds. They do not launch SE2. Repeat the approach in a test save before deploying flight changes.
