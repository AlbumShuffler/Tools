module LossGuardTests

open Xunit
open FsUnit.Xunit
open KassettenWechsler.DataRetriever.Ids.ProviderUrlIds
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

let private limits : LossGuard.LossLimits =
    { LinksAbsolute = 5
      LinksPercent = 5
      RecordsAbsolute = 3
      RecordsPercent = 5
      MinEntries = 100
      RequiredProviders = [ ProviderKind.AmazonMusic; ProviderKind.AppleMusic; ProviderKind.YoutubeMusic ] }

let private decoded (entries: int) (dropped: int) : TkkgSnapshot.Decoded =
    { Records = []; EntryCount = entries; Dropped = List.replicate dropped "dropped" }

let private counts (nonNull: int) (dropped: int) : TkkgEpisodes.LinkCounts =
    { NonNull = nonNull; Usable = nonNull - dropped; Dropped = dropped }

/// Every required provider has 50 usable links, so a test only sees the breach it sets up.
let private healthy : TkkgEpisodes.Built =
    { Episodes = []
      Warnings = []
      Links = limits.RequiredProviders |> List.map (fun kind -> kind, counts 50 0) |> Map.ofList }

let private builtWith (kind: ProviderKind) (nonNull: int) (dropped: int) : TkkgEpisodes.Built =
    { healthy with Links = healthy.Links |> Map.add kind (counts nonNull dropped) }

let private passes (result: Result<unit, string list>) : bool = Result.isOk result

let private errorsOf (result: Result<unit, string list>) : string list =
    match result with
    | Error messages -> messages
    | Ok () -> failwith "expected the guard to fail"

[<Fact>]
let ``a file at the minimum size with links for every required provider passes`` () =
    LossGuard.check limits (decoded 100 0) healthy |> passes |> should equal true

[<Theory>]
[<InlineData(100, 5, true)>]
[<InlineData(100, 6, false)>]
[<InlineData(200, 10, true)>]
[<InlineData(200, 11, false)>]
let ``dropped links may reach but not pass the larger of the absolute and percentage limit`` (nonNull: int, dropped: int, ok: bool) =
    LossGuard.check limits (decoded 100 0) (builtWith ProviderKind.AppleMusic nonNull dropped) |> passes |> should equal ok

[<Theory>]
[<InlineData(60, 3, true)>]
[<InlineData(60, 4, false)>]
[<InlineData(100, 5, true)>]
[<InlineData(100, 6, false)>]
let ``dropped records may reach but not pass the larger of the absolute and percentage limit`` (entries: int, dropped: int, ok: bool) =
    LossGuard.check { limits with MinEntries = 0 } (decoded entries dropped) healthy |> passes |> should equal ok

[<Theory>]
[<InlineData(99, false)>]
[<InlineData(100, true)>]
let ``a file with fewer entries than the minimum fails`` (entries: int, ok: bool) =
    LossGuard.check limits (decoded entries 0) healthy |> passes |> should equal ok

[<Fact>]
let ``an empty file fails and says why`` () =
    errorsOf (LossGuard.check limits (decoded 0 0) healthy)
    |> should equal [ "TKKG records: the file has 0 entries, fewer than the minimum of 100" ]

[<Fact>]
let ``a provider with stored links but none usable fails even within the drop limit`` () =
    errorsOf (LossGuard.check limits (decoded 100 0) (builtWith ProviderKind.Deezer 2 2))
    |> should equal [ "TKKG Deezer: none of the 2 stored links is usable" ]

[<Theory>]
[<InlineData(0, false)>]
[<InlineData(1, true)>]
let ``a provider served from the snapshot needs at least one stored link`` (nonNull: int, ok: bool) =
    for kind in limits.RequiredProviders do
        LossGuard.check limits (decoded 100 0) (builtWith kind nonNull 0) |> passes |> should equal ok

[<Fact>]
let ``a required provider without stored links is named in the breach`` () =
    errorsOf (LossGuard.check limits (decoded 100 0) (builtWith ProviderKind.YoutubeMusic 0 0))
    |> should equal [ "TKKG YouTube Music: no stored links, the provider is served from the snapshot" ]

[<Fact>]
let ``a required provider missing from the counts fails like one without stored links`` () =
    let built = { healthy with Links = healthy.Links |> Map.remove ProviderKind.AmazonMusic }
    errorsOf (LossGuard.check limits (decoded 100 0) built)
    |> should equal [ "TKKG Amazon Music: no stored links, the provider is served from the snapshot" ]

[<Fact>]
let ``a provider not served from the snapshot may have no stored links`` () =
    for kind in [ ProviderKind.Spotify; ProviderKind.Deezer ] do
        LossGuard.check limits (decoded 100 0) (builtWith kind 0 0) |> passes |> should equal true

[<Fact>]
let ``every breach is reported`` () =
    errorsOf (LossGuard.check limits (decoded 99 6) (builtWith ProviderKind.AmazonMusic 100 6))
    |> should equal
        [ "TKKG Amazon Music: 6 of 100 links dropped, more than the limit of 5"
          "TKKG records: the file has 99 entries, fewer than the minimum of 100"
          "TKKG records: 6 of 99 dropped, more than the limit of 4" ]

[<Fact>]
let ``the default limits are max of 5 or 5 percent for links, max of 3 or 5 percent for records, 100 entries and the snapshot providers`` () =
    LossGuard.defaultLimits |> should equal limits
