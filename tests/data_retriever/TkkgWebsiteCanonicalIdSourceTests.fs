module TkkgWebsiteCanonicalIdSourceTests

open Xunit
open FsUnit.Xunit
open KassettenWechsler.DataRetriever.Ids
open KassettenWechsler.DataRetriever.Metadata
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

let private tkkgRecord (number: int) (spotify: string option) (apple: string option) (amazon: string option) (deezer: string option) : TkkgSnapshot.TkkgRecord =
    { Number = number
      Title = $"TKKG Folge %i{number}"
      Description = "Beschreibung"
      LinkfireUrl = None
      SpotifyUrl = spotify
      AppleMusicUrl = apple
      AmazonMusicUrl = amazon
      DeezerUrl = deezer
      YoutubeMusicUrl = None
      LastChecked = None }

let private okOf (result: Result<'a, 'e>) : 'a =
    match result with
    | Ok value -> value
    | Error e -> failwith $"%A{e}"

let private errorOf (result: Result<'a, 'e>) : 'e =
    match result with
    | Error e -> e
    | Ok _ -> failwith "expected an error"

let private fullRecord =
    tkkgRecord 241
        (Some "https://open.spotify.com/album/SPOT241")
        (Some "https://music.apple.com/de/album/title/1241")
        (Some "https://music.amazon.de/albums/B0AMZ241")
        (Some "https://www.deezer.com/album/9241")

[<Fact>]
let ``the identifier is tkkg_website`` () =
    TkkgWebsiteCanonicalIdSource.identifier |> should equal "tkkg_website"

[<Fact>]
let ``every present provider id of a record maps to the record number`` () =
    TkkgWebsiteCanonicalIdSource.entries fullRecord
    |> okOf
    |> should equal [ "SPOT241", 241; "1241", 241; "B0AMZ241", 241; "9241", 241 ]

[<Fact>]
let ``a record without provider urls contributes nothing`` () =
    TkkgWebsiteCanonicalIdSource.entries (tkkgRecord 5 None None None None) |> okOf |> List.isEmpty |> should equal true

[<Fact>]
let ``a present url that yields no id is an error`` () =
    let broken = tkkgRecord 7 None None (Some "https://music.amazon.de/artists/B0AMZ") None
    match TkkgWebsiteCanonicalIdSource.entries broken with
    | Error message -> message.Contains("7") |> should equal true
    | Ok _ -> failwith "expected an error"

[<Fact>]
let ``the matcher maps every provider id of the records`` () =
    let matcher = TkkgWebsiteCanonicalIdSource.buildMatcher [ fullRecord ] |> function Ok m -> m | Error e -> failwith e
    matcher "SPOT241" |> should equal (Some (CanonicalId 241))
    matcher "1241" |> should equal (Some (CanonicalId 241))
    matcher "B0AMZ241" |> should equal (Some (CanonicalId 241))
    matcher "9241" |> should equal (Some (CanonicalId 241))

[<Fact>]
let ``an unknown id gives none`` () =
    let matcher = TkkgWebsiteCanonicalIdSource.buildMatcher [ fullRecord ] |> function Ok m -> m | Error e -> failwith e
    matcher "UNKNOWN" |> should equal None

[<Fact>]
let ``an empty snapshot gives a matcher that matches nothing`` () =
    let matcher = TkkgWebsiteCanonicalIdSource.buildMatcher [] |> function Ok m -> m | Error e -> failwith e
    matcher "SPOT241" |> should equal None

[<Fact>]
let ``the same id on the same number from two providers is accepted`` () =
    let twice = tkkgRecord 12 None (Some "https://music.apple.com/de/album/x/555") None (Some "https://www.deezer.com/album/555")
    let matcher = TkkgWebsiteCanonicalIdSource.buildMatcher [ twice ] |> function Ok m -> m | Error e -> failwith e
    matcher "555" |> should equal (Some (CanonicalId 12))

[<Fact>]
let ``the same id on two different numbers is an error`` () =
    let first = tkkgRecord 1 (Some "https://open.spotify.com/album/DUP") None None None
    let second = tkkgRecord 2 (Some "https://open.spotify.com/album/DUP") None None None
    match TkkgWebsiteCanonicalIdSource.buildMatcher [ first; second ] with
    | Error message -> message.Contains("provider id DUP is used by records 1 and 2") |> should equal true
    | Ok _ -> failwith "expected an error"

[<Fact>]
let ``createCanonicalIdSource passes a snapshot error through`` () =
    let result = TkkgWebsiteCanonicalIdSource.createCanonicalIdSource (Error "snapshot missing") |> fun t -> t.GetAwaiter().GetResult()
    errorOf result |> should equal "snapshot missing"

[<Fact>]
let ``createCanonicalIdSource builds a matcher from the snapshot`` () =
    let result = TkkgWebsiteCanonicalIdSource.createCanonicalIdSource (Ok [ fullRecord ]) |> fun t -> t.GetAwaiter().GetResult()
    match result with
    | Ok matcher -> matcher "SPOT241" |> should equal (Some (CanonicalId 241))
    | Error e -> failwith e

[<Fact>]
let ``a youtube browse id maps to the record number`` () =
    let youtube = { tkkgRecord 9 None None None None with YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_la82gzBUhXv" }
    TkkgWebsiteCanonicalIdSource.entries youtube |> okOf |> should equal [ "MPREb_la82gzBUhXv", 9 ]
    let matcher = TkkgWebsiteCanonicalIdSource.buildMatcher [ youtube ] |> function Ok m -> m | Error e -> failwith e
    matcher "MPREb_la82gzBUhXv" |> should equal (Some (CanonicalId 9))

[<Fact>]
let ``the same youtube id on two numbers is an error`` () =
    let first = { tkkgRecord 1 None None None None with YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_dup" }
    let second = { tkkgRecord 2 None None None None with YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_dup" }
    match TkkgWebsiteCanonicalIdSource.buildMatcher [ first; second ] with
    | Error message -> message.Contains("provider id MPREb_dup is used by records 1 and 2") |> should equal true
    | Ok _ -> failwith "expected an error"
