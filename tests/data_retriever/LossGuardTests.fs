module LossGuardTests

open Xunit
open FsUnit.Xunit
open KassettenWechsler.DataRetriever.Ids.ProviderUrlIds
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

let private limits : LossGuard.LossLimits = { LinksAbsolute = 5; LinksPercent = 5; RecordsAbsolute = 3; RecordsPercent = 5 }

let private decoded (entries: int) (dropped: int) : TkkgSnapshot.Decoded =
    { Records = []; EntryCount = entries; Dropped = List.replicate dropped "dropped" }

let private builtWith (kind: ProviderKind) (nonNull: int) (dropped: int) : TkkgEpisodes.Built =
    { Episodes = []
      Warnings = []
      Links = Map.ofList [ kind, { NonNull = nonNull; Usable = nonNull - dropped; Dropped = dropped } ] }

let private noLinks : TkkgEpisodes.Built = { Episodes = []; Warnings = []; Links = Map.empty }

let private passes (result: Result<unit, string list>) : bool = Result.isOk result

[<Theory>]
[<InlineData(100, 5, true)>]
[<InlineData(100, 6, false)>]
[<InlineData(200, 10, true)>]
[<InlineData(200, 11, false)>]
let ``dropped links may reach but not pass the larger of the absolute and percentage limit`` (nonNull: int, dropped: int, ok: bool) =
    LossGuard.check limits (decoded 0 0) (builtWith ProviderKind.AppleMusic nonNull dropped) |> passes |> should equal ok

[<Theory>]
[<InlineData(60, 3, true)>]
[<InlineData(60, 4, false)>]
[<InlineData(100, 5, true)>]
[<InlineData(100, 6, false)>]
let ``dropped records may reach but not pass the larger of the absolute and percentage limit`` (entries: int, dropped: int, ok: bool) =
    LossGuard.check limits (decoded entries dropped) noLinks |> passes |> should equal ok

[<Fact>]
let ``a provider with stored links but none usable fails even within the drop limit`` () =
    match LossGuard.check limits (decoded 0 0) (builtWith ProviderKind.Deezer 2 2) with
    | Error [ message ] -> message |> should equal "TKKG Deezer: none of the 2 stored links is usable"
    | other -> failwith $"unexpected result: %A{other}"

[<Fact>]
let ``a provider without stored links is ignored`` () =
    LossGuard.check limits (decoded 0 0) (builtWith ProviderKind.YoutubeMusic 0 0) |> passes |> should equal true

[<Fact>]
let ``every breach is reported`` () =
    match LossGuard.check limits (decoded 60 4) (builtWith ProviderKind.AmazonMusic 100 6) with
    | Error messages ->
        messages |> should equal [ "TKKG Amazon Music: 6 of 100 links dropped, more than the limit of 5"; "TKKG records: 4 of 60 dropped, more than the limit of 3" ]
    | Ok () -> failwith "expected the guard to fail"

[<Fact>]
let ``the default limits are max of 5 or 5 percent for links and max of 3 or 5 percent for records`` () =
    LossGuard.defaultLimits |> should equal limits
