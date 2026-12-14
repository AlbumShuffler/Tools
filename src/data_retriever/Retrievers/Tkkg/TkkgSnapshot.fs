module KassettenWechsler.DataRetriever.Retrievers.Tkkg.TkkgSnapshot

open System
open System.Globalization
open System.Text.Json
open FsToolkit.ErrorHandling
open KassettenWechsler.DataRetriever.Ids

type TkkgRecord = {
    Number: int
    Title: string
    Description: string
    LinkfireUrl: string option
    SpotifyUrl: string option
    AppleMusicUrl: string option
    AmazonMusicUrl: string option
    DeezerUrl: string option
    YoutubeMusicUrl: string option
    LastChecked: DateTimeOffset option
}

/// <summary>
/// The decoded records file. <c>Dropped</c> holds one warning per array entry that was left out.
/// </summary>
type Decoded = {
    Records: TkkgRecord list
    EntryCount: int
    Dropped: string list
}

let private timestampFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'"

let private property (key: string) (element: JsonElement) : Result<JsonElement, string list> =
    match element.TryGetProperty key with
    | true, value -> Ok value
    | _ -> Error [ $"key '%s{key}' is missing" ]

let private isIntegerLiteral (value: JsonElement) : bool =
    let raw = value.GetRawText()
    let digits = raw.TrimStart '-'
    digits.Length > 0 && Seq.forall Char.IsAsciiDigit digits

let private readNumber (element: JsonElement) : Result<int, string list> =
    property "number" element
    |> Result.bind (fun value ->
        if value.ValueKind <> JsonValueKind.Number then Error [ "'number' must be an integer" ]
        else
            match value.TryGetInt32() with
            | true, n when n > 0 -> Ok n
            | true, _ -> Error [ "'number' must be positive" ]
            | _ when isIntegerLiteral value -> Error [ "'number' is out of range for a 32-bit integer" ]
            | _ -> Error [ "'number' must be an integer" ])

let private readText (key: string) (element: JsonElement) : Result<string, string list> =
    property key element
    |> Result.bind (fun value ->
        if value.ValueKind <> JsonValueKind.String then Error [ $"'%s{key}' must be a non-null string" ]
        else
            let text = value.GetString()
            if String.IsNullOrWhiteSpace text then Error [ $"'%s{key}' must not be blank" ]
            else Ok text)

let isHttpsUrl (text: string) : bool =
    match Uri.TryCreate(text, UriKind.Absolute) with
    | true, uri -> uri.Scheme = Uri.UriSchemeHttps
    | _ -> false

let private readOptionalUrl (key: string) (element: JsonElement) : Result<string option, string list> =
    property key element
    |> Result.bind (fun value ->
        match value.ValueKind with
        | JsonValueKind.Null -> Ok None
        | JsonValueKind.String when isHttpsUrl (value.GetString()) -> Ok (Some (value.GetString()))
        | _ -> Error [ $"'%s{key}' must be null or an absolute https URL" ])

/// Provider links are only shape-checked here; TkkgEpisodes.build checks each link and drops only that link.
let private readOptionalLink (key: string) (element: JsonElement) : Result<string option, string list> =
    property key element
    |> Result.bind (fun value ->
        match value.ValueKind with
        | JsonValueKind.Null -> Ok None
        | JsonValueKind.String -> Ok (Some (value.GetString()))
        | _ -> Error [ $"'%s{key}' must be null or a string" ])

let private parseTimestamp (text: string) : DateTimeOffset option =
    match DateTimeOffset.TryParseExact(text, timestampFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal ||| DateTimeStyles.AdjustToUniversal) with
    | true, t -> Some t
    | _ -> None

let private timestampError = Error [ "'last_checked' must be null or a yyyy-MM-ddTHH:mm:ssZ timestamp" ]

let private readTimestampText (text: string) : Result<DateTimeOffset option, string list> =
    match parseTimestamp text with
    | Some t -> Ok (Some t)
    | None -> timestampError

let private readLastChecked (element: JsonElement) : Result<DateTimeOffset option, string list> =
    property "last_checked" element
    |> Result.bind (fun value ->
        match value.ValueKind with
        | JsonValueKind.Null -> Ok None
        | JsonValueKind.String -> readTimestampText (value.GetString())
        | _ -> timestampError)

let private checkLastCheckedHasLinkfire (element: JsonElement) : Result<unit, string list> =
    match element.TryGetProperty "linkfire_url", element.TryGetProperty "last_checked" with
    | (true, linkfire), (true, lastChecked) when linkfire.ValueKind = JsonValueKind.Null && lastChecked.ValueKind = JsonValueKind.String ->
        Error [ "'last_checked' is set but 'linkfire_url' is null" ]
    | _ -> Ok ()

let private rawNumber (element: JsonElement) : int option =
    if element.ValueKind <> JsonValueKind.Object then None
    else
        match element.TryGetProperty "number" with
        | true, value when value.ValueKind = JsonValueKind.Number -> (match value.TryGetInt32() with | true, n -> Some n | _ -> None)
        | _ -> None

let private label (index: int) (element: JsonElement) : string =
    match rawNumber element with
    | Some number -> $"record %i{index} (number %i{number})"
    | None -> $"record %i{index}"

let private decodeRecord (element: JsonElement) : Result<TkkgRecord, string list> =
    if element.ValueKind <> JsonValueKind.Object then Error [ "is not a JSON object" ]
    else
        validation {
            let! number = readNumber element
            and! title = readText "title" element
            and! description = readText "description" element
            and! linkfire = readOptionalUrl "linkfire_url" element
            and! spotify = readOptionalLink "spotify_url" element
            and! appleMusic = readOptionalLink "apple_music_url" element
            and! amazonMusic = readOptionalLink "amazon_music_url" element
            and! deezer = readOptionalLink "deezer_url" element
            and! youtube = readOptionalLink "youtube_music_url" element
            and! lastChecked = readLastChecked element
            and! _ = checkLastCheckedHasLinkfire element
            return
                { Number = number
                  Title = title
                  Description = description
                  LinkfireUrl = linkfire
                  SpotifyUrl = spotify
                  AppleMusicUrl = appleMusic
                  AmazonMusicUrl = amazonMusic
                  DeezerUrl = deezer
                  YoutubeMusicUrl = youtube
                  LastChecked = lastChecked }
        }


/// A record that breaks a record-level rule, or shares its number with another entry, is dropped with one warning.
let private decodeEntry (duplicates: Set<int>) (index: int) (element: JsonElement) : Result<TkkgRecord, string> =
    let duplicateError =
        match rawNumber element with
        | Some number when duplicates.Contains number -> [ $"duplicate number %i{number}" ]
        | _ -> []
    let checkedRecord =
        match decodeRecord element, duplicateError with
        | Ok record, [] -> Ok record
        | Ok _, errors -> Error errors
        | Error errors, duplicate -> Error (duplicate @ errors)
    let dropped (errors: string list) =
        let reasons = String.Join("; ", errors)
        $"TKKG %s{label index element} dropped: %s{reasons}"
    checkedRecord |> Result.mapError dropped


/// <summary>
/// Validates the text of the lnkto records file. Bad records are dropped with a warning each; only invalid JSON or a
/// top level that is not an array is an error. Never throws.
/// </summary>
let decode (json: string) : Result<Decoded, string list> =
    try
        use document = JsonDocument.Parse json
        let root = document.RootElement
        if root.ValueKind <> JsonValueKind.Array then Error [ "records file is not a JSON array" ]
        else
            let elements = root.EnumerateArray() |> List.ofSeq
            let duplicates =
                elements
                |> List.choose rawNumber
                |> List.countBy id
                |> List.filter (fun (_, count) -> count > 1)
                |> List.map fst
                |> Set.ofList
            let results = elements |> List.mapi (decodeEntry duplicates)
            Ok { Records = results |> List.choose Result.toOption
                 EntryCount = elements.Length
                 Dropped = results |> List.choose (function Error warning -> Some warning | Ok _ -> None) }
    with :? JsonException as ex -> Error [ $"records file is not valid JSON: %s{ex.Message}" ]


let providerUrl (kind: ProviderUrlIds.ProviderKind) (record: TkkgRecord) : string option =
    match kind with
    | ProviderUrlIds.ProviderKind.Spotify -> record.SpotifyUrl
    | ProviderUrlIds.ProviderKind.AppleMusic -> record.AppleMusicUrl
    | ProviderUrlIds.ProviderKind.AmazonMusic -> record.AmazonMusicUrl
    | ProviderUrlIds.ProviderKind.Deezer -> record.DeezerUrl
    | ProviderUrlIds.ProviderKind.YoutubeMusic -> record.YoutubeMusicUrl
