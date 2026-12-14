module KassettenWechsler.DataRetriever.Ids.ProviderUrlIds

open System
open System.Text.RegularExpressions

[<RequireQualifiedAccess>]
type ProviderKind =
    | Spotify
    | AppleMusic
    | AmazonMusic
    | Deezer
    | YoutubeMusic

let private allowedHosts (kind: ProviderKind) : string list =
    match kind with
    | ProviderKind.Spotify -> [ "open.spotify.com" ]
    | ProviderKind.AppleMusic -> [ "music.apple.com"; "geo.music.apple.com"; "geo.itunes.apple.com" ]
    | ProviderKind.AmazonMusic -> [ "music.amazon.com"; "music.amazon.de" ]
    | ProviderKind.Deezer -> [ "www.deezer.com" ]
    | ProviderKind.YoutubeMusic -> [ "music.youtube.com" ]

let private markerWords (kind: ProviderKind) : string list =
    match kind with
    | ProviderKind.AmazonMusic -> [ "album"; "albums" ]
    | _ -> [ "album" ]

let displayName (kind: ProviderKind) : string =
    match kind with
    | ProviderKind.Spotify -> "Spotify"
    | ProviderKind.AppleMusic -> "Apple Music"
    | ProviderKind.AmazonMusic -> "Amazon Music"
    | ProviderKind.Deezer -> "Deezer"
    | ProviderKind.YoutubeMusic -> "YouTube Music"

let private isAsciiDigit (c: char) = c >= '0' && c <= '9'
let private isAsciiAlphaNumeric (c: char) = Char.IsAsciiLetterOrDigit c
let private isAllDigits (value: string) = value.Length > 0 && Seq.forall isAsciiDigit value

let private youtubeBrowseIdPattern = Regex(@"\AMPREb_[A-Za-z0-9_-]+\z", RegexOptions.CultureInvariant)

/// Numeric ids have no leading zero (TS-14): "0123" is not a valid Apple or Deezer id.
let private isValidId (kind: ProviderKind) (candidate: string) : bool =
    candidate.Length > 0 &&
    match kind with
    | ProviderKind.AppleMusic
    | ProviderKind.Deezer -> candidate.[0] <> '0' && isAllDigits candidate
    | ProviderKind.Spotify
    | ProviderKind.AmazonMusic -> Seq.forall isAsciiAlphaNumeric candidate
    | ProviderKind.YoutubeMusic -> youtubeBrowseIdPattern.IsMatch candidate

let private isCountryCode (segment: string) = segment.Length = 2 && Seq.forall Char.IsAsciiLetter segment

/// Apple album links: /album/{id}, /{cc}/album/{id} or /{cc}/album/{slug}/{id}. The marker must sit directly after the country code,
/// or start the path; the slug form needs the country code (D2).
/// A numeric slug is rejected: it is an album id in the slug position, so a second numeric segment is a track or a foreign form.
let private appleAlbumCandidate (segments: string[]) : string option =
    match segments with
    | [| "album"; id |] -> Some id
    | [| cc; "album"; id |] when isCountryCode cc -> Some id
    | [| cc; "album"; slug; id |] when isCountryCode cc && not (isAllDigits slug) -> Some id
    | _ -> None

/// The segment after the album marker that holds the id for the non-Apple providers: exactly one segment, nothing after it.
let private singleSegmentId (afterMarker: string[]) : string option =
    match afterMarker with
    | [| id |] -> Some id
    | _ -> None

let private extractAppleId (uri: Uri) (segments: string[]) : string option =
    appleAlbumCandidate segments
    |> Option.bind (fun segment ->
        if uri.Host = "geo.itunes.apple.com" then
            if segment.StartsWith("id", StringComparison.Ordinal) then Some (segment.Substring 2)
            else None
        else Some segment)
    |> Option.filter (isValidId ProviderKind.AppleMusic)

/// YouTube Music browse links: exactly /browse/{MPREb_id}. The full token, prefix included, is the id (TS-28).
/// A /playlist link has no browse segment and gives None.
let private extractYoutubeId (segments: string[]) : string option =
    match segments with
    | [| "browse"; id |] -> Some id |> Option.filter (isValidId ProviderKind.YoutubeMusic)
    | _ -> None

let private extractGenericId (kind: ProviderKind) (segments: string[]) : string option =
    let markers = markerWords kind
    match Array.tryFindIndex (fun s -> List.contains s markers) segments with
    | None -> None
    | Some index ->
        singleSegmentId segments[index + 1 ..]
        |> Option.filter (fun id -> isValidId kind id && not (List.contains id markers))

let isHttpsUrl (text: string) : bool =
    match Uri.TryCreate(text, UriKind.Absolute) with
    | true, uri -> uri.Scheme = Uri.UriSchemeHttps
    | _ -> false

/// <summary>
/// Extracts the provider's album id from a stored record URL. Returns None unless the URL is an https album link on an allowed host
/// whose id is the last meaningful segment of the album path.
/// </summary>
let extractId (kind: ProviderKind) (url: string) : string option =
    match Uri.TryCreate(url, UriKind.Absolute) with
    | true, uri when uri.Scheme = Uri.UriSchemeHttps && List.contains uri.Host (allowedHosts kind) ->
        let segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
        match kind with
        | ProviderKind.AppleMusic -> extractAppleId uri segments
        | ProviderKind.YoutubeMusic -> extractYoutubeId segments
        | _ -> extractGenericId kind segments
    | _ -> None
