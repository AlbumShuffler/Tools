module TkkgRetrieverTests

open System
open System.Net.Http
open Xunit
open FsUnit.Xunit
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever
open KassettenWechsler.DataRetriever.Ids
open KassettenWechsler.DataRetriever.Retrievers
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

let private tkkgRecord (number: int) (spotify: string option) (apple: string option) (amazon: string option) : TkkgSnapshot.TkkgRecord =
    { Number = number
      Title = $"TKKG Folge %i{number}"
      Description = $"Beschreibung %i{number}"
      LinkfireUrl = None
      SpotifyUrl = spotify
      AppleMusicUrl = apple
      AmazonMusicUrl = amazon
      DeezerUrl = None
      YoutubeMusicUrl = None
      LastChecked = None }

let private records : TkkgSnapshot.TkkgRecord list =
    [ tkkgRecord 1 None None (Some "https://music.amazon.de/albums/B0AAA")
      tkkgRecord 2 None None (Some "https://music.amazon.de/albums/B0BBB")
      tkkgRecord 3 None None None ]

let private okOf (result: Result<'a, 'e>) : 'a =
    match result with
    | Ok value -> value
    | Error e -> failwith $"%A{e}"

let private errorOf (result: Result<'a, 'e>) : 'e =
    match result with
    | Error e -> e
    | Ok _ -> failwith "expected an error"

let private tkkgSource (providerId: string) : Inputs.Source =
    { ProviderId = providerId; ContentId = Constants.TkkgSpotifyId; Type = "artist"; IgnoreIds = []; ItemNameFilter = [] }

[<Fact>]
let ``a present provider url maps to an audiobook`` () =
    let record = tkkgRecord 241 (Some "https://open.spotify.com/album/abc123") None None
    let book = TkkgRetriever.toAudiobook ProviderUrlIds.ProviderKind.Spotify record |> okOf |> Option.get
    book.Id |> should equal "abc123"
    book.Name |> should equal "TKKG Folge 241"
    book.UrlToOpen |> should equal "https://open.spotify.com/album/abc123"
    book.Images |> List.isEmpty |> should equal true
    book.Description |> should equal (Some "Beschreibung 241")

[<Fact>]
let ``a null provider field is skipped without an error`` () =
    let record = tkkgRecord 241 (Some "https://open.spotify.com/album/abc123") None None
    TkkgRetriever.toAudiobook ProviderUrlIds.ProviderKind.AppleMusic record |> okOf |> should equal None

[<Fact>]
let ``a present url that yields no id is an error naming the record and provider`` () =
    let record = tkkgRecord 241 None None (Some "https://music.amazon.de/artists/B0AAA")
    match TkkgRetriever.toAudiobook ProviderUrlIds.ProviderKind.AmazonMusic record with
    | Error message ->
        message.Contains("241") |> should equal true
        message.Contains("Amazon Music") |> should equal true
    | Ok _ -> failwith "expected an error"

[<Fact>]
let ``retrieve passes a snapshot error through unchanged`` () =
    TkkgRetriever.retrieve ProviderUrlIds.ProviderKind.AppleMusic (Error "snapshot failed") (tkkgSource "apple")
    |> errorOf
    |> should equal "snapshot failed"

[<Fact>]
let ``retrieve returns the predefined artist and the mapped books`` () =
    match TkkgRetriever.retrieve ProviderUrlIds.ProviderKind.AmazonMusic (Ok records) (tkkgSource "amazon") with
    | Ok (artist, books) ->
        artist.Name |> should equal "TKKG"
        artist.Id |> should equal Constants.TkkgSpotifyId
        books |> List.map _.Id |> should equal [ "B0AAA"; "B0BBB" ]
    | Error e -> failwith e

[<Fact>]
let ``amazon tkkg arm applies the source filters to the tkkg books`` () =
    let src =
        { (tkkgSource "amazon") with
            IgnoreIds = [ "B0AAA" ]
            ItemNameFilter = [ "Folge 2" ] }
    let result = Amazon.retriever (new HttpClient()) (Ok records) src |> fun t -> t.GetAwaiter().GetResult()
    match result with
    | Ok (_, books) -> books |> List.isEmpty |> should equal true
    | Error e -> failwith e

[<Fact>]
let ``amazon tkkg arm returns the unfiltered books when no filter is set`` () =
    let result = Amazon.retriever (new HttpClient()) (Ok records) (tkkgSource "amazon") |> fun t -> t.GetAwaiter().GetResult()
    match result with
    | Ok (_, books) -> books |> List.map _.Id |> should equal [ "B0AAA"; "B0BBB" ]
    | Error e -> failwith e

[<Fact>]
let ``apple tkkg arm applies the source filters to the tkkg books`` () =
    let appleRecords = [ tkkgRecord 1 None (Some "https://music.apple.com/de/album/x/111") None; tkkgRecord 2 None (Some "https://music.apple.com/de/album/y/222") None ]
    let src = { (tkkgSource "apple") with IgnoreIds = [ "111" ] }
    let result = Apple.retriever (new HttpClient()) (Ok appleRecords) src |> fun t -> t.GetAwaiter().GetResult()
    match result with
    | Ok (_, books) -> books |> List.map _.Id |> should equal [ "222" ]
    | Error e -> failwith e

[<Fact>]
let ``apple tkkg arm applies the item name filter to the tkkg books`` () =
    let appleRecords = [ tkkgRecord 1 None (Some "https://music.apple.com/de/album/x/111") None; tkkgRecord 2 None (Some "https://music.apple.com/de/album/y/222") None ]
    let src = { (tkkgSource "apple") with ItemNameFilter = [ "Folge 2" ] }
    let result = Apple.retriever (new HttpClient()) (Ok appleRecords) src |> fun t -> t.GetAwaiter().GetResult()
    match result with
    | Ok (_, books) -> books |> List.map _.Id |> should equal [ "111" ]
    | Error e -> failwith e

[<Fact>]
let ``a snapshot error reaches the amazon tkkg arm as an error`` () =
    let result = Amazon.retriever (new HttpClient()) (Error "no snapshot") (tkkgSource "amazon") |> fun t -> t.GetAwaiter().GetResult()
    errorOf result |> should equal "no snapshot"

[<Fact>]
let ``a present youtube url maps to an audiobook with the browse token as id and the stored url to open`` () =
    let record = { tkkgRecord 241 None None None with YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_la82gzBUhXv" }
    let book = TkkgRetriever.toAudiobook ProviderUrlIds.ProviderKind.YoutubeMusic record |> okOf |> Option.get
    book.Id |> should equal "MPREb_la82gzBUhXv"
    book.UrlToOpen |> should equal "https://music.youtube.com/browse/MPREb_la82gzBUhXv"
    book.Description |> should equal (Some "Beschreibung 241")

[<Fact>]
let ``youtube tkkg arm applies the source filters to the tkkg books`` () =
    let youtubeRecords =
        [ { tkkgRecord 1 None None None with YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_aaa" }
          { tkkgRecord 2 None None None with YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_bbb" } ]
    let src = { (tkkgSource "youtube") with IgnoreIds = [ "MPREb_aaa" ] }
    let result = YoutubeMusic.retriever (new HttpClient()) (Ok youtubeRecords) src |> fun t -> t.GetAwaiter().GetResult()
    match result with
    | Ok (_, books) -> books |> List.map _.Id |> should equal [ "MPREb_bbb" ]
    | Error e -> failwith e

[<Fact>]
let ``youtube tkkg arm applies the item name filter to the tkkg books`` () =
    let youtubeRecords =
        [ { tkkgRecord 1 None None None with YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_aaa" }
          { tkkgRecord 2 None None None with YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_bbb" } ]
    let src = { (tkkgSource "youtube") with ItemNameFilter = [ "Folge 2" ] }
    let result = YoutubeMusic.retriever (new HttpClient()) (Ok youtubeRecords) src |> fun t -> t.GetAwaiter().GetResult()
    match result with
    | Ok (_, books) -> books |> List.map _.Id |> should equal [ "MPREb_aaa" ]
    | Error e -> failwith e

[<Fact>]
let ``a snapshot error reaches the youtube tkkg arm as an error`` () =
    let result = YoutubeMusic.retriever (new HttpClient()) (Error "no snapshot") (tkkgSource "youtube") |> fun t -> t.GetAwaiter().GetResult()
    errorOf result |> should equal "no snapshot"

[<Fact>]
let ``youtube arm skips a record with a null youtube url even when youtube_list_id is set`` () =
    let json =
        """[{"number": 241, "title": "TKKG Folge 241", "description": "Beschreibung", "linkfire_url": null, "spotify_url": null, "apple_music_url": null, "amazon_music_url": null, "deezer_url": null, "youtube_music_url": null, "youtube_list_id": "OLAK5uy_kRv2ylSZJaIBFdf3ZPqKMeBadFqVg8BBE", "last_checked": null}]"""
    let decoded = TkkgSnapshot.decode json |> okOf
    decoded.Head.YoutubeMusicUrl |> should equal None
    let result = YoutubeMusic.retriever (new HttpClient()) (Ok decoded) (tkkgSource "youtube") |> fun t -> t.GetAwaiter().GetResult()
    match result with
    | Ok (_, books) -> books |> List.isEmpty |> should equal true
    | Error e -> failwith e
