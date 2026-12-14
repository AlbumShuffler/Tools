module TkkgRetrieverTests

open System
open System.Net
open System.Net.Http
open System.Text
open System.Threading
open System.Threading.Tasks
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

let private episodesOf (records: TkkgSnapshot.TkkgRecord list) : TkkgEpisodes.TkkgEpisode list =
    (TkkgEpisodes.build records).Episodes

let private retrievedIds (kind: ProviderUrlIds.ProviderKind) (records: TkkgSnapshot.TkkgRecord list) (source: Inputs.Source) : string list =
    TkkgRetriever.retrieveFrom kind (episodesOf records) source |> snd |> List.map _.Id

let private tkkgSource (providerId: string) : Inputs.Source =
    { ProviderId = providerId; ContentId = Constants.TkkgSpotifyId; Type = "artist"; IgnoreIds = []; ItemNameFilter = [] }

[<Fact>]
let ``a usable provider album maps to an audiobook`` () =
    let episode = episodesOf [ tkkgRecord 241 (Some "https://open.spotify.com/album/abc123") None None ] |> List.head
    let book = TkkgRetriever.toAudiobook ProviderUrlIds.ProviderKind.Spotify episode |> Option.get
    book.Id |> should equal "abc123"
    book.Name |> should equal "TKKG Folge 241"
    book.UrlToOpen |> should equal "https://open.spotify.com/album/abc123"
    book.Images |> List.isEmpty |> should equal true
    book.Description |> should equal (Some "Beschreibung 241")

[<Fact>]
let ``an episode without an album for the provider gives no audiobook`` () =
    let episode = episodesOf [ tkkgRecord 241 (Some "https://open.spotify.com/album/abc123") None None ] |> List.head
    TkkgRetriever.toAudiobook ProviderUrlIds.ProviderKind.AppleMusic episode |> should equal None

[<Fact>]
let ``retrieveFrom returns the predefined artist and the mapped books`` () =
    let artist, books = TkkgRetriever.retrieveFrom ProviderUrlIds.ProviderKind.AmazonMusic (episodesOf records) (tkkgSource "amazon")
    artist.Name |> should equal "TKKG"
    artist.Id |> should equal Constants.TkkgSpotifyId
    books |> List.map _.Id |> should equal [ "B0AAA"; "B0BBB" ]

[<Fact>]
let ``retrieveFrom applies both amazon source filters`` () =
    let src = { (tkkgSource "amazon") with IgnoreIds = [ "B0AAA" ]; ItemNameFilter = [ "Folge 2" ] }
    retrievedIds ProviderUrlIds.ProviderKind.AmazonMusic records src |> List.isEmpty |> should equal true

let private appleRecords =
    [ tkkgRecord 1 None (Some "https://music.apple.com/de/album/x/111") None
      tkkgRecord 2 None (Some "https://music.apple.com/de/album/y/222") None ]

[<Fact>]
let ``retrieveFrom applies the apple ignore ids and item name filter`` () =
    retrievedIds ProviderUrlIds.ProviderKind.AppleMusic appleRecords { (tkkgSource "apple") with IgnoreIds = [ "111" ] } |> should equal [ "222" ]
    retrievedIds ProviderUrlIds.ProviderKind.AppleMusic appleRecords { (tkkgSource "apple") with ItemNameFilter = [ "Folge 2" ] } |> should equal [ "111" ]

[<Fact>]
let ``a youtube album maps to an audiobook with the browse token as id and the stored url to open`` () =
    let episode = episodesOf [ { tkkgRecord 241 None None None with YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_la82gzBUhXv" } ] |> List.head
    let book = TkkgRetriever.toAudiobook ProviderUrlIds.ProviderKind.YoutubeMusic episode |> Option.get
    book.Id |> should equal "MPREb_la82gzBUhXv"
    book.UrlToOpen |> should equal "https://music.youtube.com/browse/MPREb_la82gzBUhXv"
    book.Description |> should equal (Some "Beschreibung 241")

let private youtubeRecords =
    [ { tkkgRecord 1 None None None with YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_aaa" }
      { tkkgRecord 2 None None None with YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_bbb" } ]

[<Fact>]
let ``retrieveFrom applies the youtube ignore ids and item name filter`` () =
    retrievedIds ProviderUrlIds.ProviderKind.YoutubeMusic youtubeRecords { (tkkgSource "youtube") with IgnoreIds = [ "MPREb_aaa" ] } |> should equal [ "MPREb_bbb" ]
    retrievedIds ProviderUrlIds.ProviderKind.YoutubeMusic youtubeRecords { (tkkgSource "youtube") with ItemNameFilter = [ "Folge 2" ] } |> should equal [ "MPREb_aaa" ]

[<Fact>]
let ``retrieveFrom skips a record with a null youtube url even when youtube_list_id is set`` () =
    let json =
        """[{"number": 241, "title": "TKKG Folge 241", "description": "Beschreibung", "linkfire_url": null, "spotify_url": null, "apple_music_url": null, "amazon_music_url": null, "deezer_url": null, "youtube_music_url": null, "youtube_list_id": "OLAK5uy_kRv2ylSZJaIBFdf3ZPqKMeBadFqVg8BBE", "last_checked": null}]"""
    let decoded = (TkkgSnapshot.decode json |> okOf).Records
    decoded.Head.YoutubeMusicUrl |> should equal None
    retrievedIds ProviderUrlIds.ProviderKind.YoutubeMusic decoded (tkkgSource "youtube") |> List.isEmpty |> should equal true

[<Fact>]
let ``retrieveFrom leaves out a dropped link`` () =
    let mixed = tkkgRecord 7 None None (Some "https://music.amazon.de/artists/B0AAA") :: records
    retrievedIds ProviderUrlIds.ProviderKind.AmazonMusic mixed (tkkgSource "amazon") |> should equal [ "B0AAA"; "B0BBB" ]

[<Fact>]
let ``retrieveFrom maps the episodes of each kind and applies the source filters`` () =
    let mixed =
        [ { tkkgRecord 1 (Some "https://open.spotify.com/album/S1") (Some "https://music.apple.com/de/album/x/111") (Some "https://music.amazon.de/albums/B0AAA") with
              YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_aaa" }
          { tkkgRecord 2 None (Some "https://music.apple.com/album/222") (Some "https://music.amazon.de/albums/B0BBB") with
              YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_bbb" } ]
    retrievedIds ProviderUrlIds.ProviderKind.AmazonMusic mixed (tkkgSource "amazon") |> should equal [ "B0AAA"; "B0BBB" ]
    retrievedIds ProviderUrlIds.ProviderKind.AppleMusic mixed { (tkkgSource "apple") with IgnoreIds = [ "111" ] } |> should equal [ "222" ]
    retrievedIds ProviderUrlIds.ProviderKind.YoutubeMusic mixed { (tkkgSource "youtube") with ItemNameFilter = [ "Folge 1" ] } |> should equal [ "MPREb_bbb" ]
    retrievedIds ProviderUrlIds.ProviderKind.Spotify mixed (tkkgSource "spotify") |> should equal [ "S1" ]

[<Fact>]
let ``providerKindOf ignores case and rejects providers without stored tkkg links`` () =
    TkkgRetriever.providerKindOf "Amazon" |> okOf |> should equal ProviderUrlIds.ProviderKind.AmazonMusic
    TkkgRetriever.providerKindOf "apple" |> okOf |> should equal ProviderUrlIds.ProviderKind.AppleMusic
    TkkgRetriever.providerKindOf "YOUTUBE" |> okOf |> should equal ProviderUrlIds.ProviderKind.YoutubeMusic
    (TkkgRetriever.providerKindOf "spotify" |> errorOf).Contains("'spotify'") |> should equal true

type private FakeHandler(respond: unit -> HttpResponseMessage) =
    inherit HttpMessageHandler()
    member val Calls = 0 with get, set
    override this.SendAsync(_request: HttpRequestMessage, _cancellationToken: CancellationToken) =
        this.Calls <- this.Calls + 1
        Task.FromResult(respond ())

let private settings =
    [ "LINKFIRE_DATA_RETRIEVAL", "ghp_secret_token"; "LINKFIRE_GITHUB_REPO", "owner/lnkto" ]

let private lookupOf (pairs: (string * string) list) (name: string) : string option =
    pairs |> List.tryFind (fun (k, _) -> k = name) |> Option.map snd

let private contentsReply (recordsJson: string) () =
    let content = Convert.ToBase64String(Encoding.UTF8.GetBytes recordsJson)
    let message = new HttpResponseMessage(HttpStatusCode.OK)
    message.Content <- new StringContent("{\"type\":\"file\",\"encoding\":\"base64\",\"content\":\"" + content + "\"}")
    message

let private load (lookup: string -> string option) (respond: unit -> HttpResponseMessage) =
    let handler = new FakeHandler(respond)
    use client = new HttpClient(handler)
    let result = TkkgRetriever.loadWith lookup client |> fun t -> t.GetAwaiter().GetResult()
    handler.Calls, result

let private recordJson (number: int) : string =
    $"""{{"number": %i{number}, "title": "TKKG Folge %i{number}", "description": "Beschreibung", "linkfire_url": null, "spotify_url": null, "apple_music_url": "https://music.apple.com/album/%i{1000 + number}", "amazon_music_url": "https://music.amazon.de/albums/B0%i{number}", "deezer_url": null, "youtube_music_url": "https://music.youtube.com/browse/MPREb_%i{number}", "last_checked": null}}"""

let private fileOf (entries: string list) : string = "[" + String.Join(", ", entries) + "]"

/// The guard's minimum size, each record with an Amazon, Apple and YouTube link.
let private validRecords : string list = [ for number in 1 .. LossGuard.defaultLimits.MinEntries -> recordJson number ]

[<Fact>]
let ``loadWith reads, fetches and decodes the records file`` () =
    let calls, result = load (lookupOf settings) (contentsReply (fileOf validRecords))
    calls |> should equal 1
    let loaded = okOf result
    loaded.Episodes |> List.map _.Number |> should equal [ 1 .. 100 ]
    loaded.Warnings |> List.isEmpty |> should equal true

[<Fact>]
let ``loadWith with missing settings fails before any http call`` () =
    let calls, result = load (lookupOf []) (contentsReply "[]")
    calls |> should equal 0
    errorOf result |> should equal "TKKG snapshot: TKKG source needs LINKFIRE_DATA_RETRIEVAL and LINKFIRE_GITHUB_REPO; missing: LINKFIRE_DATA_RETRIEVAL, LINKFIRE_GITHUB_REPO"

[<Fact>]
let ``loadWith marks a rejected token as a snapshot error without echoing the token`` () =
    let error = load (lookupOf settings) (fun () -> new HttpResponseMessage(HttpStatusCode.Unauthorized)) |> snd |> errorOf
    error.StartsWith("TKKG snapshot: ") |> should equal true
    error.Contains("401") |> should equal true
    error.Contains("ghp_secret_token") |> should equal false

[<Fact>]
let ``loadWith joins several config errors into one message`` () =
    let _, result = load (lookupOf [ "LINKFIRE_GITHUB_PATH", "/bad" ]) (contentsReply "[]")
    let lines = (errorOf result).Split(Environment.NewLine)
    lines.Length |> should equal 2
    lines[1] |> should equal "LINKFIRE_GITHUB_PATH is not a valid repository path"

[<Fact>]
let ``loadWith turns a throwing handler into an error`` () =
    let calls, result = load (lookupOf settings) (fun () -> raise (HttpRequestException "boom"))
    calls |> should equal 1
    errorOf result |> should equal "TKKG snapshot: GitHub request failed: HttpRequestException"

[<Fact>]
let ``loadWith turns a throwing lookup into an error instead of a faulted task`` () =
    let calls, result = load (fun _ -> raise (InvalidOperationException "no env")) (contentsReply "[]")
    calls |> should equal 0
    errorOf result |> should equal "TKKG snapshot: could not be loaded: InvalidOperationException"

[<Fact>]
let ``loadWith keeps the warnings of records dropped within the limit`` () =
    let loaded = load (lookupOf settings) (contentsReply (fileOf (validRecords @ [ "5"; "6" ]))) |> snd |> okOf
    loaded.Episodes.Length |> should equal 100
    loaded.Warnings |> should equal [ "TKKG entry #101 dropped: is not a JSON object"; "TKKG entry #102 dropped: is not a JSON object" ]

[<Fact>]
let ``loadWith fails when too many records are dropped and lists them, joined, without the token`` () =
    let error = load (lookupOf settings) (contentsReply (fileOf (validRecords @ List.replicate 6 "5"))) |> snd |> errorOf
    let lines = error.Split(Environment.NewLine)
    lines.Length |> should equal 7
    lines[0] |> should equal "TKKG snapshot: TKKG records: 6 of 106 dropped, more than the limit of 5"
    error.Contains("ghp_secret_token") |> should equal false

[<Fact>]
let ``loadWith fails when no stored link of a provider is usable and lists the dropped link`` () =
    let json = (fileOf validRecords).Replace("https://music.amazon.de/albums/", "https://music.amazon.de/artists/")
    let error = load (lookupOf settings) (contentsReply json) |> snd |> errorOf
    error.Contains("Amazon Music: none of the 100 stored links is usable") |> should equal true
    error.Contains("TKKG record 1: Amazon Music link dropped") |> should equal true
    error.Contains("music.amazon.de") |> should equal false

[<Fact>]
let ``loadWith fails on an empty records file`` () =
    let error = load (lookupOf settings) (contentsReply "[]") |> snd |> errorOf
    error.Contains("TKKG records: the file has 0 entries, fewer than the minimum of 100") |> should equal true

[<Fact>]
let ``loadWith fails on a truncated records file`` () =
    let error = load (lookupOf settings) (contentsReply (fileOf validRecords.Tail)) |> snd |> errorOf
    error |> should equal "TKKG snapshot: TKKG records: the file has 99 entries, fewer than the minimum of 100"

[<Fact>]
let ``loadWith fails when a provider served from the snapshot has no stored links`` () =
    let json = Text.RegularExpressions.Regex.Replace(fileOf validRecords, "\"https://music\\.youtube\\.com/[^\"]+\"", "null")
    let error = load (lookupOf settings) (contentsReply json) |> snd |> errorOf
    error |> should equal "TKKG snapshot: TKKG YouTube Music: no stored links, the provider is served from the snapshot"

[<Fact>]
let ``every provider served from the snapshot is required by the default loss limits`` () =
    [ Constants.AmazonProviderName; Constants.AppleProviderName; Constants.YoutubeProviderName ]
    |> List.map (TkkgRetriever.providerKindOf >> okOf)
    |> List.sort
    |> should equal (List.sort LossGuard.defaultLimits.RequiredProviders)

[<Fact>]
let ``memoByClient runs once for concurrent callers of one client and again for another client`` () =
    let callers = 3
    let calls = ref 0
    use first = new HttpClient()
    use second = new HttpClient()
    use start = new Barrier(callers)
    use entered = new CountdownEvent(callers)
    let counting (client: HttpClient) : Task<int> =
        Interlocked.Increment calls |> ignore
        if obj.ReferenceEquals(client, first) then
            entered.Signal() |> ignore
            // A correct memo lets one caller in, so this wait runs out. A racy memo lets all callers in, each one counted.
            entered.Wait(TimeSpan.FromMilliseconds 500.0) |> ignore
        Task.FromResult 7
    let memo = TkkgRetriever.memoByClient counting
    let call () =
        start.SignalAndWait()
        (memo first).GetAwaiter().GetResult()
    let results = [| for _ in 1 .. callers -> Task.Factory.StartNew<int>(call, TaskCreationOptions.LongRunning) |]
    Task.WhenAll(results).GetAwaiter().GetResult() |> should equal [| 7; 7; 7 |]
    calls.Value |> should equal 1
    (memo second).GetAwaiter().GetResult() |> should equal 7
    calls.Value |> should equal 2
