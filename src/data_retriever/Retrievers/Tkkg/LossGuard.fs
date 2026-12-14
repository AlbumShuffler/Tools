module KassettenWechsler.DataRetriever.Retrievers.Tkkg.LossGuard

open System
open KassettenWechsler.DataRetriever.Ids

type LossLimits = {
    LinksAbsolute: int
    LinksPercent: int
    RecordsAbsolute: int
    RecordsPercent: int
    MinEntries: int
    RequiredProviders: ProviderUrlIds.ProviderKind list
}

/// <summary>
/// D1a: per provider more than max(5, 5 %) dropped links fails; more than max(3, 5 %) dropped records fails.
/// A file with fewer than 100 entries, or without stored links for a provider TKKG serves from the snapshot, fails.
/// </summary>
let defaultLimits : LossLimits =
    { LinksAbsolute = 5
      LinksPercent = 5
      RecordsAbsolute = 3
      RecordsPercent = 5
      MinEntries = 100
      RequiredProviders = [ ProviderUrlIds.ProviderKind.AmazonMusic; ProviderUrlIds.ProviderKind.AppleMusic; ProviderUrlIds.ProviderKind.YoutubeMusic ] }

/// The larger of the absolute limit and the percentage of n (integer division).
let private limit (absolute: int) (percent: int) (n: int) : int = Math.Max(absolute, n * percent / 100)

let private noLinks : TkkgEpisodes.LinkCounts = { NonNull = 0; Usable = 0; Dropped = 0 }

let private linkBreach (limits: LossLimits) (kind: ProviderUrlIds.ProviderKind) (counts: TkkgEpisodes.LinkCounts) : string option =
    let name = ProviderUrlIds.displayName kind
    let allowed = limit limits.LinksAbsolute limits.LinksPercent counts.NonNull
    if counts.NonNull = 0 then
        if List.contains kind limits.RequiredProviders then Some $"TKKG %s{name}: no stored links, the provider is served from the snapshot"
        else None
    elif counts.Usable = 0 then Some $"TKKG %s{name}: none of the %i{counts.NonNull} stored links is usable"
    elif counts.Dropped > allowed then Some $"TKKG %s{name}: %i{counts.Dropped} of %i{counts.NonNull} links dropped, more than the limit of %i{allowed}"
    else None

let private entryBreach (limits: LossLimits) (decoded: TkkgSnapshot.Decoded) : string option =
    if decoded.EntryCount < limits.MinEntries then Some $"TKKG records: the file has %i{decoded.EntryCount} entries, fewer than the minimum of %i{limits.MinEntries}"
    else None

let private recordBreach (limits: LossLimits) (decoded: TkkgSnapshot.Decoded) : string option =
    let allowed = limit limits.RecordsAbsolute limits.RecordsPercent decoded.EntryCount
    let dropped = decoded.Dropped.Length
    if dropped > allowed then Some $"TKKG records: %i{dropped} of %i{decoded.EntryCount} dropped, more than the limit of %i{allowed}"
    else None

/// <summary>
/// Fails when more data was dropped than the limits allow, or when the file or a required provider column is empty or
/// truncated, so bad data never shrinks the output silently.
/// </summary>
let check (limits: LossLimits) (decoded: TkkgSnapshot.Decoded) (built: TkkgEpisodes.Built) : Result<unit, string list> =
    let kinds = Set.union (Set.ofSeq built.Links.Keys) (Set.ofList limits.RequiredProviders)
    let breaches =
        (kinds |> Seq.toList |> List.choose (fun kind -> linkBreach limits kind (built.Links |> Map.tryFind kind |> Option.defaultValue noLinks)))
        @ List.choose id [ entryBreach limits decoded; recordBreach limits decoded ]
    match breaches with
    | [] -> Ok ()
    | _ -> Error breaches
