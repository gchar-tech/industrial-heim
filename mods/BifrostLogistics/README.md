# Bifrost Logistics

**Development preview 0.1.0. Use a disposable world.** The server calculates the next shipment without moving cargo, consuming fuel or advancing the queue. Placing pieces, operating controls and using the chests do change the world. Remove all custom pieces before uninstalling.

The [design](DESIGN.md) describes the target behaviour. This preview registers two chest-based pieces, a channel control and a full-load lever. It reads serialized inventories through ZDOMan, including records outside active zones. Items with custom metadata are excluded from preview calculations. Fuel ports, transaction recovery, ownership coordination and actual delivery are still in development.

## Build and test

Use PowerShell and .NET SDK 10. Run from this directory. Supply the game's Managed directory and the BepInEx directory containing core/BepInEx.dll and plugins/Jotunn.dll.

```powershell
dotnet run --project tests/Tests.csproj
./build.ps1 -Managed $Managed -BepInEx $BepInEx
```

The scheduler tests run independently of the game. Compilation produces bin/BifrostLogistics.dll. For an isolated test install the plugin on the server and every client with BepInEx and Jötunn.

## Manual test plan

1. Start without Conveyor Belts. Build a sender and a receiver from the hammer's Misc tab. Set matching channels with the square controls. Check the receiver lever defaults to full loads.
2. Deposit nine ore. Expect a waiting message in the server log after a scan. Add one ore and expect a ten-unit preview. Check inventory counts stay unchanged.
3. Disable full loads and remove one ore. Expect nine units. Restart the world and verify the channel and lever persist.
4. Repeat with the sender outside every player's active area. Compare the preview against the loaded case.
5. Repeat with Conveyor Belts 0.7.0. Check Link can insert cargo into the sender and extract it from the receiver. The optional adapter adds these two prefab names to Link.Chests. MinistryHydro Batch handles local belt buffering separately.

These in-game checks are pending. Do not deploy the preview to a live save.
