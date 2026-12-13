# Teleport FX sequence

This suite links the production `CoinCourierTeleportFx.cs` and `PixelFxPlayer.cs` with the
Unity doubles from `tests/coin-courier-visuals`. It checks the goblin and assistant strips,
one SpriteRenderer per endpoint, source sorting and layer, and frame F2 at the .12s and .18s
reveal anchors. It also checks body-source validation, the 20-effect cap, generation-safe
cancellation, pause, and frame deduplication.

Run the host and Android branch checks with .NET 8.

```sh
dotnet run -c Release --project tests/teleport-fx-sequence/SequenceTests.csproj
dotnet run -c Release -p:AndroidFlipYTest=true --project tests/teleport-fx-sequence/SequenceTests.csproj
```

The old LineRenderer frame exporter was retired with the stripe implementation.
