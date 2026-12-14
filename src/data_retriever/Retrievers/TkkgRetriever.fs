module KassettenWechsler.DataRetriever.Retrievers.TkkgRetriever

open System
open System.Collections.Concurrent
open System.Net.Http
open System.Threading
open System.Threading.Tasks
open FsToolkit.ErrorHandling
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever
open KassettenWechsler.DataRetriever.Ids
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

type Loaded = { Records: TkkgSnapshot.TkkgRecord list }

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
/// Maps one record to an audiobook for the given provider. A null provider field is an unresolved record and gives None.
/// A present URL that yields no id is an error.
/// </summary>
let toAudiobook (kind: ProviderUrlIds.ProviderKind) (record: TkkgSnapshot.TkkgRecord) : Result<Outputs.Audiobook option, string> =
    match TkkgSnapshot.providerUrl kind record with
    | None -> Ok None
    | Some url ->
        match ProviderUrlIds.extractId kind url with
        | Some id ->
            Ok (Some { Outputs.Audiobook.Id = id
                       Outputs.Audiobook.Name = record.Title
                       Outputs.Audiobook.UrlToOpen = url
                       Outputs.Audiobook.Images = []
                       Outputs.Audiobook.Description = Some record.Description })
        | None -> Error (TkkgSnapshot.unusableUrlError kind record.Number)


let private audiobooksOf (kind: ProviderUrlIds.ProviderKind) (records: TkkgSnapshot.TkkgRecord list) : Result<Outputs.Audiobook list, string> =
    records
    |> List.map (toAudiobook kind)
    |> List.sequenceResultA
    |> Result.mapError joinLines
    |> Result.map (List.choose id)


/// <summary>
/// Maps all records of the snapshot for one provider. Filters are applied by the caller.
/// </summary>
let retrieve (kind: ProviderUrlIds.ProviderKind) (snapshot: Result<TkkgSnapshot.TkkgRecord list, string>) (source: Inputs.Source)
    : Result<Intermediate.Artist * Outputs.Audiobook list, string> =
    snapshot
    |> Result.bind (audiobooksOf kind)
    |> Result.map (fun books -> source.ContentId |> createPredefinedTkkgArtist, books)


/// <summary>
/// Maps all records for one provider and applies the source filters (D3).
/// </summary>
let retrieveFrom (kind: ProviderUrlIds.ProviderKind) (records: TkkgSnapshot.TkkgRecord list) (source: Inputs.Source)
    : Result<Intermediate.Artist * Outputs.Audiobook list, string> =
    audiobooksOf kind records
    |> Result.map (fun books -> createPredefinedTkkgArtist source.ContentId, AudiobookFilter.applySourceFilters source books)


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
/// Reads the settings, fetches and decodes the records file. Never throws and never returns a faulted task.
/// </summary>
let loadWith (lookup: string -> string option) (client: HttpClient) : Task<Result<Loaded, string>> =
    task {
        try
            return!
                taskResult {
                    let! source = SnapshotConfig.load lookup |> Result.mapError joinLines
                    let! json = GitHubContents.fetchRecordsFile client source
                    let! records = TkkgSnapshot.decode json |> Result.mapError joinLines
                    return { Records = records }
                }
        with ex ->
            return Error $"TKKG snapshot could not be loaded: %s{ex.GetType().Name}"
    }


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


/// <summary>
/// Loads and validates the snapshot before any provider call, so a bad config or snapshot fails the run first.
/// </summary>
let initialize (client: HttpClient) : Task<Result<unit, string>> =
    getSnapshot client |> TaskResult.ignore


let retriever (client: HttpClient) (source: Inputs.Source) : Task<Result<Intermediate.Artist * Outputs.Audiobook list, string>> =
    taskResult {
        let! kind = providerKindOf source.ProviderId
        let! loaded = getSnapshot client
        return! retrieveFrom kind loaded.Records source
    }
