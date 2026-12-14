module KassettenWechsler.DataRetriever.Metadata.TkkgWebsiteCanonicalIdSource

open System
open System.Net.Http
open System.Threading.Tasks
open FsToolkit.ErrorHandling
open KassettenWechsler.DataRetriever.Ids
open KassettenWechsler.DataRetriever.Retrievers
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

[<Literal>]
let identifier = "tkkg_website"

let private providerKinds =
    [ ProviderUrlIds.ProviderKind.Spotify
      ProviderUrlIds.ProviderKind.AppleMusic
      ProviderUrlIds.ProviderKind.AmazonMusic
      ProviderUrlIds.ProviderKind.Deezer
      ProviderUrlIds.ProviderKind.YoutubeMusic ]

/// <summary>
/// Every (provider id, record number) pair of one record. Null provider fields contribute nothing.
/// </summary>
let entries (record: TkkgSnapshot.TkkgRecord) : Result<(string * int) list, string> =
    providerKinds
    |> List.choose (fun kind ->
        TkkgSnapshot.providerUrl kind record
        |> Option.map (fun url ->
            match ProviderUrlIds.extractId kind url with
            | Some id -> Ok (id, record.Number)
            | None -> Error (TkkgSnapshot.unusableUrlError kind record.Number)))
    |> List.sequenceResultA
    |> Result.mapError (fun errors -> String.Join(Environment.NewLine, errors))


/// <summary>
/// Builds the lookup from provider id to canonical id. The same id on two different records is an error.
/// </summary>
let buildMatcher (records: TkkgSnapshot.TkkgRecord list) : Result<CanonicalIdMatcher, string> =
    records
    |> List.map entries
    |> List.sequenceResultA
    |> Result.mapError (fun errors -> String.Join(Environment.NewLine, errors))
    |> Result.bind (fun perRecord ->
        let pairs = perRecord |> List.concat |> List.distinct
        let conflict =
            pairs
            |> List.groupBy fst
            |> List.tryPick (fun (id, group) ->
                match group |> List.map snd |> List.distinct with
                | [ _ ] -> None
                | numbers ->
                    let joined = numbers |> List.map (fun n -> $"%i{n}") |> String.concat " and "
                    Some $"provider id %s{id} is used by records %s{joined}")
        match conflict with
        | Some error -> Error error
        | None ->
            let lookup = pairs |> Map.ofList
            Ok (fun (input: string) -> Map.tryFind input lookup |> Option.map CanonicalId.create))


/// <summary>
/// Builds the matcher from the snapshot that <c>TkkgRetriever</c> loaded for this client.
/// </summary>
let createCanonicalIdSource (client: HttpClient) : Task<Result<CanonicalIdMatcher, string>> =
    taskResult {
        let! loaded = TkkgRetriever.getSnapshot client
        return! buildMatcher loaded.Records
    }
