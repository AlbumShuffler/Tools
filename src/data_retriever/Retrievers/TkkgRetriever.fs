module KassettenWechsler.DataRetriever.Retrievers.TkkgRetriever

open System
open System.Collections.Concurrent
open System.Net.Http
open System.Threading
open System.Threading.Tasks
open FsToolkit.ErrorHandling
open Spectre.Console
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever
open KassettenWechsler.DataRetriever.Ids
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

type Loaded = { Episodes: TkkgEpisodes.TkkgEpisode list; Warnings: string list }

let createPredefinedTkkgArtist contentId =
    let coverArt =
        { Outputs.Image.Url = "https://image-cdn-ak.spotifycdn.com/image/ab67706c0000da8474b24948e58929c727c4d642"
          Outputs.Image.Height = 300
          Outputs.Image.Width = 300 }
    { Intermediate.Artist.Id = contentId
      Intermediate.Artist.Name = "TKKG"
      Intermediate.Artist.Images = [ coverArt ] }


let private joinLines (errors: string seq) : string = String.Join(Environment.NewLine, errors)


/// <summary>
/// The audiobook of one episode for the given provider. None when the episode has no usable album there.
/// </summary>
let toAudiobook (kind: ProviderUrlIds.ProviderKind) (episode: TkkgEpisodes.TkkgEpisode) : Outputs.Audiobook option =
    episode.Albums
    |> Map.tryFind kind
    |> Option.map (fun album ->
        { Outputs.Audiobook.Id = album.Id
          Outputs.Audiobook.Name = episode.Title
          Outputs.Audiobook.UrlToOpen = album.Url
          Outputs.Audiobook.Images = []
          Outputs.Audiobook.Description = Some episode.Description })


/// <summary>
/// Maps all episodes for one provider and applies the source filters (D3).
/// </summary>
let retrieveFrom (kind: ProviderUrlIds.ProviderKind) (episodes: TkkgEpisodes.TkkgEpisode list) (source: Inputs.Source)
    : Intermediate.Artist * Outputs.Audiobook list =
    createPredefinedTkkgArtist source.ContentId,
    episodes |> List.choose (toAudiobook kind) |> AudiobookFilter.applySourceFilters source


/// <summary>
/// The provider kind whose stored TKKG links serve the given provider id. Only providers without an API path for TKKG have one.
/// </summary>
let providerKindOf (providerId: string) : Result<ProviderUrlIds.ProviderKind, string> =
    let matches (name: string) = String.Equals(providerId, name, StringComparison.InvariantCultureIgnoreCase)
    if matches Constants.AmazonProviderName then Ok ProviderUrlIds.ProviderKind.AmazonMusic
    elif matches Constants.AppleProviderName then Ok ProviderUrlIds.ProviderKind.AppleMusic
    elif matches Constants.YoutubeProviderName then Ok ProviderUrlIds.ProviderKind.YoutubeMusic
    else Error $"TKKG content is not available from provider '%s{providerId}'"


/// <summary>
/// Reads the settings, fetches, decodes and checks the records file, then applies the loss guard.
/// Never throws and never returns a faulted task. A guard breach lists the breaches, then every warning.
/// Errors start with "TKKG snapshot: ", as they surface under Program's unrelated CLI step.
/// </summary>
let loadWith (lookup: string -> string option) (client: HttpClient) : Task<Result<Loaded, string>> =
    let loading = task {
        try
            return!
                taskResult {
                    let! source = SnapshotConfig.load lookup |> Result.mapError joinLines
                    let! json = GitHubContents.fetchRecordsFile client source
                    let! decoded = TkkgSnapshot.decode json |> Result.mapError joinLines
                    let built = TkkgEpisodes.build decoded.Records
                    let warnings = decoded.Dropped @ built.Warnings
                    do! LossGuard.check LossGuard.defaultLimits decoded built |> Result.mapError (fun breaches -> joinLines (breaches @ warnings))
                    return { Episodes = built.Episodes; Warnings = warnings }
                }
        with ex ->
            return Error $"could not be loaded: %s{ex.GetType().Name}"
    }
    loading |> TaskResult.mapError (fun error -> $"TKKG snapshot: %s{error}")


/// <summary>
/// Runs <c>f</c> at most once per client, also for concurrent first callers. Later calls share the first task.
/// </summary>
let memoByClient (f: HttpClient -> Task<'a>) : HttpClient -> Task<'a> =
    let cache = ConcurrentDictionary<HttpClient, Lazy<Task<'a>>>(HashIdentity.Reference)
    fun client ->
        cache.GetOrAdd(client, fun c -> Lazy<Task<'a>>((fun () -> f c), LazyThreadSafetyMode.ExecutionAndPublication)).Value


/// <summary>
/// The snapshot of this run, loaded on first use. Process-global: tests use <c>loadWith</c> and <c>memoByClient</c> instead.
/// </summary>
let getSnapshot : HttpClient -> Task<Result<Loaded, string>> =
    memoByClient (loadWith SnapshotConfig.environmentLookup)


let private printWarnings (warnings: string list) : unit =
    if not warnings.IsEmpty then
        let noun = if warnings.Length = 1 then "warning" else "warnings"
        AnsiConsole.WriteLine()
        AnsiConsole.MarkupLineInterpolated($"[yellow]TKKG snapshot: {warnings.Length} {noun}[/]")
        for warning in warnings do
            AnsiConsole.MarkupLineInterpolated($"[yellow]WARNING[/] {warning}")


/// <summary>
/// Loads and validates the snapshot before any provider call, so a bad config or snapshot fails the run first, and prints
/// its warnings once per client: a second call returns the first result without printing again.
/// </summary>
let initialize : HttpClient -> Task<Result<unit, string>> =
    memoByClient (fun client -> getSnapshot client |> TaskResult.map (fun loaded -> printWarnings loaded.Warnings))


let retriever (client: HttpClient) (source: Inputs.Source) : Task<Result<Intermediate.Artist * Outputs.Audiobook list, string>> =
    taskResult {
        let! kind = providerKindOf source.ProviderId
        let! loaded = getSnapshot client
        return retrieveFrom kind loaded.Episodes source
    }
