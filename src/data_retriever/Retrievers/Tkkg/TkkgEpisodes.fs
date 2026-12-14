module KassettenWechsler.DataRetriever.Retrievers.Tkkg.TkkgEpisodes

open System
open System.Text.RegularExpressions
open FsToolkit.ErrorHandling
open KassettenWechsler.DataRetriever.Ids.ProviderUrlIds

type ProviderAlbum = { Id: string; Url: string }

/// <summary>
/// One TKKG record with its usable provider albums only.
/// </summary>
type TkkgEpisode = {
    Number: int
    Title: string
    Description: string
    Albums: Map<ProviderKind, ProviderAlbum>
}

type LinkCounts = { NonNull: int; Usable: int; Dropped: int }

type Built = {
    Episodes: TkkgEpisode list
    Warnings: string list
    Links: Map<ProviderKind, LinkCounts>
}

type private Claim = { Owner: int; Kind: ProviderKind; Album: ProviderAlbum }

let private providerKinds =
    [ ProviderKind.Spotify; ProviderKind.AppleMusic; ProviderKind.AmazonMusic; ProviderKind.Deezer; ProviderKind.YoutubeMusic ]

/// Stricter than lnkto's codec: lnkto stores only the browse form, without a query (TS-27).
let private youtubeBrowseUrl = Regex(@"\Ahttps://music\.youtube\.com/browse/MPREb_[A-Za-z0-9_-]+\z", RegexOptions.CultureInvariant)

/// The album id of a stored link, or the reason it cannot be used. The reason never contains the URL.
let private albumId (kind: ProviderKind) (url: string) : Result<string, string> =
    if not (isHttpsUrl url) then Error "not an https URL"
    elif kind = ProviderKind.YoutubeMusic && not (youtubeBrowseUrl.IsMatch url) then Error "not a music.youtube.com browse URL"
    else extractId kind url |> Result.requireSome "not a valid album link"

let private linkWarning (number: int) (kind: ProviderKind) (reason: string) : string =
    $"TKKG record %i{number}: %s{displayName kind} link dropped, %s{reason}"

let private conflictWarning (id: string) (owners: int list) (kinds: ProviderKind list) : string =
    let numbers = String.Join(" and ", owners)
    let providers = String.Join(", ", kinds |> List.map displayName)
    $"TKKG records %s{numbers}: %s{providers} id %s{id} is used by more than one record, dropped from all of them"

let private storedLinks (record: TkkgSnapshot.TkkgRecord) : (ProviderKind * Result<Claim, string>) list =
    providerKinds
    |> List.choose (fun kind ->
        TkkgSnapshot.providerUrl kind record
        |> Option.map (fun url ->
            albumId kind url
            |> Result.map (fun id -> { Owner = record.Number; Kind = kind; Album = { Id = id; Url = url } })
            |> Result.mapError (linkWarning record.Number kind)
            |> fun checkedLink -> kind, checkedLink))

/// Ids claimed by more than one record number, each with its warning. Same id on the same number is not a conflict.
let private conflicts (claims: Claim list) : (string * string) list =
    claims
    |> List.groupBy _.Album.Id
    |> List.choose (fun (id, group) ->
        match group |> List.map _.Owner |> List.distinct |> List.sort with
        | [ _ ] -> None
        | owners -> Some (id, conflictWarning id owners (group |> List.map _.Kind |> List.distinct)))

let private countLinks (stored: ProviderKind list) (kept: Claim list) : Map<ProviderKind, LinkCounts> =
    let tally (kinds: ProviderKind list) = kinds |> List.countBy id |> Map.ofList
    let countOf kind counts = counts |> Map.tryFind kind |> Option.defaultValue 0
    let storedCounts = tally stored
    let usableCounts = tally (kept |> List.map _.Kind)
    providerKinds
    |> List.map (fun kind ->
        let nonNull = countOf kind storedCounts
        let usable = countOf kind usableCounts
        kind, { NonNull = nonNull; Usable = usable; Dropped = nonNull - usable })
    |> Map.ofList

let private toEpisode (albumsByNumber: Map<int, Claim list>) (record: TkkgSnapshot.TkkgRecord) : TkkgEpisode =
    { Number = record.Number
      Title = record.Title
      Description = record.Description
      Albums =
        albumsByNumber
        |> Map.tryFind record.Number
        |> Option.defaultValue []
        |> List.map (fun claim -> claim.Kind, claim.Album)
        |> Map.ofList }

/// <summary>
/// Checks every stored provider link. A bad link drops only that link. An id claimed by two record numbers is dropped from
/// every claimant; conflicts are computed over all extractable ids, whatever else is wrong. Records are never dropped here.
/// </summary>
let build (records: TkkgSnapshot.TkkgRecord list) : Built =
    let stored = records |> List.collect storedLinks
    let claims = stored |> List.choose (snd >> Result.toOption)
    let linkWarnings = stored |> List.choose (fun (_, link) -> match link with Error warning -> Some warning | Ok _ -> None)
    let conflicted = conflicts claims
    let conflictedIds = conflicted |> List.map fst |> Set.ofList
    let kept = claims |> List.filter (fun claim -> not (conflictedIds.Contains claim.Album.Id))
    let albumsByNumber = kept |> List.groupBy _.Owner |> Map.ofList
    { Episodes = records |> List.map (toEpisode albumsByNumber)
      Warnings = linkWarnings @ (conflicted |> List.map snd)
      Links = countLinks (stored |> List.map fst) kept }
