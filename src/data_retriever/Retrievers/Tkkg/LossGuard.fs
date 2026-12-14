module KassettenWechsler.DataRetriever.Retrievers.Tkkg.LossGuard

open System
open KassettenWechsler.DataRetriever.Ids

type LossLimits = {
    LinksAbsolute: int
    LinksPercent: int
    RecordsAbsolute: int
    RecordsPercent: int
}

/// D1a: per provider more than max(5, 5 %) dropped links fails; more than max(3, 5 %) dropped records fails.
let defaultLimits : LossLimits = { LinksAbsolute = 5; LinksPercent = 5; RecordsAbsolute = 3; RecordsPercent = 5 }

/// The larger of the absolute limit and the percentage of n (integer division).
let private limit (absolute: int) (percent: int) (n: int) : int = Math.Max(absolute, n * percent / 100)

let private linkBreach (limits: LossLimits) (kind: ProviderUrlIds.ProviderKind) (counts: TkkgEpisodes.LinkCounts) : string option =
    let name = ProviderUrlIds.displayName kind
    let allowed = limit limits.LinksAbsolute limits.LinksPercent counts.NonNull
    if counts.NonNull = 0 then None
    elif counts.Usable = 0 then Some $"TKKG %s{name}: none of the %i{counts.NonNull} stored links is usable"
    elif counts.Dropped > allowed then Some $"TKKG %s{name}: %i{counts.Dropped} of %i{counts.NonNull} links dropped, more than the limit of %i{allowed}"
    else None

let private recordBreach (limits: LossLimits) (decoded: TkkgSnapshot.Decoded) : string option =
    let allowed = limit limits.RecordsAbsolute limits.RecordsPercent decoded.EntryCount
    let dropped = decoded.Dropped.Length
    if dropped > allowed then Some $"TKKG records: %i{dropped} of %i{decoded.EntryCount} dropped, more than the limit of %i{allowed}"
    else None

/// <summary>
/// Fails when more data was dropped than the limits allow, so bad data never shrinks the output silently.
/// </summary>
let check (limits: LossLimits) (decoded: TkkgSnapshot.Decoded) (built: TkkgEpisodes.Built) : Result<unit, string list> =
    let breaches =
        (built.Links |> Map.toList |> List.choose (fun (kind, counts) -> linkBreach limits kind counts))
        @ Option.toList (recordBreach limits decoded)
    match breaches with
    | [] -> Ok ()
    | _ -> Error breaches
