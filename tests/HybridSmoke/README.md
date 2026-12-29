# HybridCoop smoke tests

From the repository root run `dotnet run --project tests/HybridSmoke -c Release` with the .NET 9 SDK.

The project links the production lobby, packet router, carry controller and boss summon manager. Two local peers exercise their state transitions. The gameplay harness queues packets and swaps simulated Unity state for each client. It checks effect calls, input handling and scene requests. Steam connectivity, real game physics, rendering, boss room layouts and native save files need in-game verification.

The hybrid9 cases include cancellation during ascent, host-first loading, readiness on both peers, and withholding boss AI until descent completes. Use two clients with the same build to check the light, character visibility and camera fade during a real transition.
