# Source Code - Extra Hands 1.0.0

- `Plugin.cs`: BepInEx entry point, extra `ENT_Player.Hand` creation, input (`InputManager.GetButton`) bridge, hand prop/inventory handhold arrays, and Harmony safety patches (computer OS hand positions and HoldDrop perks).
- `SettingsTab.cs`: injects the `EXTRA HANDS` tab into the game's Controls settings `UI_TabGroup` and handles keybind recording and skin cycling.
- `ExtraHands.csproj`: .NET 8 SDK project targeting `netstandard2.1`.

## Building

Install the .NET SDK (7 or 8). From this `src` folder run:

```
dotnet build -c Release -p:ManagedDir="<path to White Knuckle_Data\Managed>" -p:BepInExCoreDir="<path to profile BepInEx\core>"
```

Output DLL: `bin/Release/netstandard2.1/ExtraHands.dll`. Do not set `DefineConstants=SELFTEST` (the test harness is not included).
