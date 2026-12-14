module KassettenWechsler.DataRetriever.Metadata.TkkgWebsiteCanonicalIdSource

open System.Net.Http
open System.Threading.Tasks
open FsToolkit.ErrorHandling
open KassettenWechsler.DataRetriever.Ids
open KassettenWechsler.DataRetriever.Retrievers
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

[<Literal>]
let identifier = "tkkg_website"

/// <summary>
/// Maps every usable provider album id of the episodes to the episode number. Conflicting ids were dropped by the build.
/// </summary>
let toCanonicalId (episodes: TkkgEpisodes.TkkgEpisode list) : CanonicalIdMatcher =
    let lookup =
        episodes
        |> List.collect (fun episode -> episode.Albums |> Map.values |> Seq.map (fun album -> album.Id, episode.Number) |> List.ofSeq)
        |> Map.ofList
    fun (input: string) -> Map.tryFind input lookup |> Option.map CanonicalId.create


/// <summary>
/// Builds the matcher from the snapshot that <c>TkkgRetriever</c> loaded for this client.
/// </summary>
let createCanonicalIdSource (client: HttpClient) : Task<Result<CanonicalIdMatcher, string>> =
    TkkgRetriever.getSnapshot client |> TaskResult.map (fun loaded -> toCanonicalId loaded.Episodes)
