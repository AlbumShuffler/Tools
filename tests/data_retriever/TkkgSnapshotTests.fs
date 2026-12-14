module TkkgSnapshotTests

open System
open Xunit
open FsUnit.Xunit
open KassettenWechsler.DataRetriever.Ids
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

let private defaults : (string * string) list =
    [ "number", "241"
      "title", "\"TKKG Folge 241\""
      "description", "\"Beschreibung\""
      "linkfire_url", "null"
      "spotify_url", "\"https://open.spotify.com/album/abc123\""
      "apple_music_url", "\"https://music.apple.com/de/album/x/1234\""
      "amazon_music_url", "\"https://music.amazon.de/albums/B0ABC\""
      "deezer_url", "\"https://www.deezer.com/album/42\""
      "youtube_music_url", "null"
      "last_checked", "null" ]

let private withField (key: string) (value: string) =
    defaults |> List.map (fun (k, v) -> if k = key then (k, value) else (k, v))

let private withoutField (key: string) =
    defaults |> List.filter (fun (k, _) -> k <> key)

let private recordJson (fields: (string * string) list) =
    "{" + (fields |> List.map (fun (k, v) -> $"\"%s{k}\": %s{v}") |> String.concat ", ") + "}"

let private arrayJson (records: string list) = "[" + String.concat ", " records + "]"

let private okOf result =
    match result with
    | Ok (decoded: TkkgSnapshot.Decoded) -> decoded.Records
    | Error (errors: string list) -> failwith (String.concat " | " errors)

let private errorsOf result =
    match result with
    | Error errors -> errors
    | Ok _ -> failwith "expected the decode to fail"

[<Fact>]
let ``a valid file decodes into a record`` () =
    let records = TkkgSnapshot.decode (arrayJson [ recordJson defaults ]) |> okOf
    records.Length |> should equal 1
    let record = records.Head
    record.Number |> should equal 241
    record.Title |> should equal "TKKG Folge 241"
    record.Description |> should equal "Beschreibung"
    record.LinkfireUrl |> should equal None
    record.SpotifyUrl |> should equal (Some "https://open.spotify.com/album/abc123")
    record.LastChecked |> should equal None

[<Fact>]
let ``an empty array is valid`` () =
    TkkgSnapshot.decode "[]" |> okOf |> List.isEmpty |> should equal true

[<Fact>]
let ``a top level object is rejected`` () =
    errorsOf (TkkgSnapshot.decode (recordJson defaults)) |> should equal [ "records file is not a JSON array" ]

[<Fact>]
let ``invalid json is rejected without throwing`` () =
    let errors = errorsOf (TkkgSnapshot.decode "[{")
    errors.Head.StartsWith("records file is not valid JSON") |> should equal true

[<Theory>]
[<InlineData("number")>]
[<InlineData("title")>]
[<InlineData("description")>]
[<InlineData("linkfire_url")>]
[<InlineData("spotify_url")>]
[<InlineData("apple_music_url")>]
[<InlineData("amazon_music_url")>]
[<InlineData("deezer_url")>]
[<InlineData("last_checked")>]
let ``a missing key is rejected`` (key: string) =
    let errors = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson (withoutField key) ]))
    errors |> List.exists (fun e -> e.Contains($"'%s{key}'")) |> should equal true

[<Theory>]
[<InlineData("number")>]
[<InlineData("title")>]
[<InlineData("description")>]
let ``null in a non nullable field is rejected`` (key: string) =
    let errors = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson (withField key "null") ]))
    errors |> List.exists (fun e -> e.Contains($"'%s{key}'")) |> should equal true

[<Fact>]
let ``null in every nullable field is accepted`` () =
    let fields =
        defaults
        |> List.map (fun (k, v) -> if k = "number" || k = "title" || k = "description" then (k, v) else (k, "null"))
    let records = TkkgSnapshot.decode (arrayJson [ recordJson fields ]) |> okOf
    records.Head.SpotifyUrl |> should equal None
    records.Head.DeezerUrl |> should equal None

[<Theory>]
[<InlineData("0")>]
[<InlineData("-1")>]
[<InlineData("\"241\"")>]
[<InlineData("241.5")>]
let ``a number that is not a positive integer is rejected`` (value: string) =
    let errors = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson (withField "number" value) ]))
    errors.Length |> should equal 1

[<Theory>]
[<InlineData("2147483648")>]
[<InlineData("-2147483649")>]
[<InlineData("99999999999999999999999")>]
let ``an integer outside the int32 range is reported as out of range`` (value: string) =
    let errors = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson (withField "number" value) ]))
    errors |> should equal [ "record 0: 'number' is out of range for a 32-bit integer" ]

[<Fact>]
let ``duplicate numbers are rejected`` () =
    let errors = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson defaults; recordJson defaults ]))
    errors |> should equal [ "duplicate number 241" ]

[<Fact>]
let ``a duplicate is reported even when its twin has another invalid field`` () =
    let twin = recordJson (withField "title" "\"\"")
    let errors = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson defaults; twin ]))
    errors |> should contain "duplicate number 241"
    errors |> List.exists (fun e -> e.Contains("'title' must not be blank")) |> should equal true

[<Fact>]
let ``a blank title or description is rejected`` () =
    let blankTitle = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson (withField "title" "\"   \"") ]))
    blankTitle.Length |> should equal 1
    let blankDescription = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson (withField "description" "\"\"") ]))
    blankDescription.Length |> should equal 1

[<Fact>]
let ``a http url is rejected`` () =
    let errors = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson (withField "spotify_url" "\"http://open.spotify.com/album/abc123\"") ]))
    errors.Length |> should equal 1

[<Theory>]
[<InlineData("\"2026-08-01T10:15:30+00:00\"")>]
[<InlineData("\"2026-08-01T10:15:30\"")>]
[<InlineData("\"2026-08-01 10:15:30Z\"")>]
[<InlineData("12345")>]
let ``a last_checked that is not a yyyy-MM-ddTHH:mm:ssZ timestamp is rejected`` (value: string) =
    let fields = withField "linkfire_url" "\"https://linkfire.com/x\"" |> List.map (fun (k, v) -> if k = "last_checked" then (k, value) else (k, v))
    let errors = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson fields ]))
    errors.Length |> should equal 1

[<Fact>]
let ``a valid last_checked is parsed as utc`` () =
    let fields =
        withField "linkfire_url" "\"https://linkfire.com/x\""
        |> List.map (fun (k, v) -> if k = "last_checked" then (k, "\"2026-08-01T10:15:30Z\"") else (k, v))
    let records = TkkgSnapshot.decode (arrayJson [ recordJson fields ]) |> okOf
    records.Head.LastChecked |> should equal (Some (DateTimeOffset(2026, 8, 1, 10, 15, 30, TimeSpan.Zero)))

[<Fact>]
let ``last_checked set while linkfire_url is null is rejected`` () =
    let fields = withField "last_checked" "\"2026-08-01T10:15:30Z\""
    let errors = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson fields ]))
    errors.Length |> should equal 1

[<Fact>]
let ``unknown keys are ignored`` () =
    let fields = defaults @ [ "future_field", "42" ]
    TkkgSnapshot.decode (arrayJson [ recordJson fields ]) |> okOf |> List.length |> should equal 1

[<Fact>]
let ``every problem of every record is collected in one run`` () =
    let first = recordJson (withField "title" "\"\"")
    let second = recordJson (withField "spotify_url" "\"http://open.spotify.com/album/abc123\"" |> List.map (fun (k, v) -> if k = "number" then (k, "242") else (k, v)))
    errorsOf (TkkgSnapshot.decode (arrayJson [ first; second ])) |> List.length |> should equal 2

[<Fact>]
let ``a non object element is rejected`` () =
    let errors = errorsOf (TkkgSnapshot.decode "[5]")
    errors |> should equal [ "record 0: is not a JSON object" ]

[<Fact>]
let ``providerUrl returns the stored url for the matching provider`` () =
    let record = TkkgSnapshot.decode (arrayJson [ recordJson defaults ]) |> okOf |> List.head
    TkkgSnapshot.providerUrl ProviderUrlIds.ProviderKind.Spotify record |> should equal (Some "https://open.spotify.com/album/abc123")
    TkkgSnapshot.providerUrl ProviderUrlIds.ProviderKind.Deezer record |> should equal (Some "https://www.deezer.com/album/42")

[<Fact>]
let ``youtube_music_url is a required key`` () =
    let errors = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson (withoutField "youtube_music_url") ]))
    errors.Length |> should equal 1
    errors.Head.Contains "key 'youtube_music_url' is missing" |> should equal true

[<Fact>]
let ``youtube_music_url null and the browse form are accepted`` () =
    let nullRecord = TkkgSnapshot.decode (arrayJson [ recordJson defaults ]) |> okOf |> List.head
    nullRecord.YoutubeMusicUrl |> should equal None
    let browse = withField "youtube_music_url" "\"https://music.youtube.com/browse/MPREb_la82gzBUhXv\""
    let record = TkkgSnapshot.decode (arrayJson [ recordJson browse ]) |> okOf |> List.head
    record.YoutubeMusicUrl |> should equal (Some "https://music.youtube.com/browse/MPREb_la82gzBUhXv")

[<Fact>]
let ``youtube_music_url playlist, http, query and non-album forms are rejected`` () =
    for value in [ "https://music.youtube.com/playlist?list=OLAK5uy_abc"; "http://music.youtube.com/browse/MPREb_abc"; "https://music.youtube.com/browse/MPREb_abc?si=1"; "https://music.youtube.com/browse/PLabc" ] do
        let errors = errorsOf (TkkgSnapshot.decode (arrayJson [ recordJson (withField "youtube_music_url" ("\"" + value + "\"")) ]))
        errors.Length |> should equal 1
        errors.Head.Contains "'youtube_music_url' must be a music.youtube.com browse URL" |> should equal true

[<Fact>]
let ``providerUrl returns the stored youtube url`` () =
    let record = { (TkkgSnapshot.decode (arrayJson [ recordJson defaults ]) |> okOf |> List.head) with YoutubeMusicUrl = Some "https://music.youtube.com/browse/MPREb_x" }
    TkkgSnapshot.providerUrl ProviderUrlIds.ProviderKind.YoutubeMusic record |> should equal (Some "https://music.youtube.com/browse/MPREb_x")
