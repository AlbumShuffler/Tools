// For more information see https://aka.ms/fsharp-console-apps

open System
open System.IO
open System.Net.Http
open System.Threading.Tasks
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever
open FsToolkit.ErrorHandling
open Spectre.Console


/// <summary>
/// Describes an intermediate product that is used in the retriever chain.
/// </summary>
type IntermediateRetrieverResult = {
    Artist: Outputs.ArtistInfo
    Audiobooks: Outputs.Audiobook list
    ProviderId: string
}


[<CLIMutable>]
type MetadataConfig = {
    CanonicalIdSources: Map<string, string>
    // TODO: Replace with some "non-DTO"
    Merges: KassettenWechsler.DataRetriever.Merger.MetadataMerger.MergerDto list
}

/// <summary>
/// Reads the contents of the given file.
/// </summary>
/// <returns>
/// Result.Ok if the file was read successfully, Result.Error otherwise
/// </returns>
let readFileContent (filePath: string) : Result<string, string> =
    try
        if File.Exists(filePath) then
            Ok(File.ReadAllText(filePath))
        else
            Error $"File not found: {filePath} (current working directory: {Environment.CurrentDirectory.TrimEnd([|'\r'; '\n'|])})"
    with
    | ex -> Error $"Error reading file: {ex.Message}"


/// <summary>
/// Tries to parse the given string as an <see cref="Input"/>
/// </summary>
/// <returns>
/// Result.Ok if the interpretation is successful, Result.Error otherwise
/// </returns>
let parseInput (json: string) : Result<Inputs.Config, string> =
    try
        let config = KassettenWechsler.Shared.Json.deserialize<Inputs.Config>(json)
        // TODO: add a validation at some point?
        if obj.ReferenceEquals(config, null) then Error "Deserialization returned null."
        else Ok config
    with ex ->
        Error $"Failed to parse the input file: {ex.Message}"


let parseMetadataInput (json: string) : Result<MetadataConfig, string> =
    try
        let config = KassettenWechsler.Shared.Json.deserialize<MetadataConfig>(json)
        // TODO: add a validation at some point?
        if obj.ReferenceEquals(config, null) then Error "Deserialization returned null."
        else Ok config
    with ex ->
        Error $"Failed to parse metadata config file: {ex.Message}"


let operateForSingleContent (retrievers: Map<string, Retrievers.Retrievers.Retriever>) (ctx: ProgressContext) (content: Inputs.Content) =
    let tasks =
        content.Sources
        |> List.map (fun source ->
                let progressTrackerDescription = $"Downloading %s{content.ShortName} from %s{source.ProviderId} ... "
                let progressTracker = ctx.AddTask(progressTrackerDescription + "[yellow]<RUNNING>[/]", true, 1.0)
                let matchingRetriever = retrievers[source.ProviderId]
                source
                |> matchingRetriever
                |> TaskResult.map (fun (artist, books) ->
                        do progressTracker.Description <- progressTrackerDescription + $"[blue]%s{books.Length.ToString().PadLeft(3, ' ')}[/] ITEMS"
                        do progressTracker.StopTask()
                        let outputArtist = Intermediate.combineArtistAndInputContent artist content
                        { Artist = outputArtist; Audiobooks = books; ProviderId = source.ProviderId }
                    )
            )
    tasks |> List.sequenceTaskResultA


/// <summary>
/// Executes the data retrieval operation using the provided configuration.
/// </summary>
let operate creationDate (retrievers: Map<string, Retrievers.Retrievers.Retriever>) (ctx: ProgressContext) (config: Inputs.Config)  : Task<Result<Outputs.Output list, string list>> =
    
    let getSingleContent = operateForSingleContent retrievers ctx

    let matchingProvider providerId =
        config.Providers
        |> List.tryFind (fun p -> String.Equals(providerId, p.Id, StringComparison.InvariantCultureIgnoreCase))
        |> function
           | Some p -> Outputs.createProvider p.Id p.Name p.Icon p.Logo
           | None -> failwithf $"Could not find provider '%s{providerId}'"
    
    
    taskResult {
        let allResults = System.Collections.Generic.List<IntermediateRetrieverResult>()
        for content in config.Content do
            let! result = content |> getSingleContent
            do allResults.AddRange(result)
            
        let outputs =
            allResults
            |> Seq.groupBy _.ProviderId
            |> Seq.map (fun (providerId, results) ->
                let audiobooks =
                    results
                    |> Seq.map (fun result -> result.Artist, result.Audiobooks)
                    |> List.ofSeq
                let provider = providerId |> matchingProvider
                { Outputs.Output.CreationDate = creationDate
                  Outputs.Output.Provider = provider
                  Outputs.Output.Audiobooks = audiobooks })
            |> List.ofSeq
            
        let sortedOutputs =
            outputs
            |> List.map (fun output ->
                let sortedAudiobooks =
                    output.Audiobooks
                    |> List.sortBy (fun (artist, _) ->
                        let originalContent = config.Content |> List.find (fun c -> c.ShortName = artist.ShortName)
                        originalContent.Priority)
                        
                { output with Audiobooks = sortedAudiobooks })
        return sortedOutputs
    }
    

let configureRetrievers (client: HttpClient) (spotify: Retrievers.Spotify.SpotifyConfig) (tidal: Retrievers.Tidal.TidalConfig)
    : Task<Result<Map<string, Retrievers.Retrievers.Retriever>, string>> =
    taskResult {
        do! Retrievers.TkkgRetriever.initialize client
        let retrieverArray : (string * Retrievers.Retrievers.Retriever) array =
            [|
            Constants.AmazonProviderName, Retrievers.Amazon.retriever client
            Constants.AppleProviderName, Retrievers.Apple.retriever client
            Constants.DeezerProviderName, Retrievers.Deezer.retriever client
            Constants.SpotifyProviderName, Retrievers.Spotify.retriever { ClientId = spotify.ClientId; ClientSecret = spotify.ClientSecret }
            Constants.TidalProviderName, Retrievers.Tidal.retriever client { ClientId = tidal.ClientId; ClientSecret = tidal.ClientSecret }
            Constants.YoutubeProviderName, Retrievers.YoutubeMusic.retriever client
            |]
        return retrieverArray |> Map.ofArray |> Map.map (fun _ r -> Retrievers.DuplicateTitles.withoutDuplicateTitles r)
    }


let configureCanonicalIdSources (client: HttpClient) : Map<string, Task<Result<Metadata.CanonicalIdMatcher, string>>> =
    let metadataArray : (string * Task<Result<Metadata.CanonicalIdMatcher, string>>) array =
        [|
        Metadata.DmdCanonicalIdSource.identifier, Metadata.DmdCanonicalIdSource.createCanonicalIdSource client
        Metadata.TkkgWebsiteCanonicalIdSource.identifier, Metadata.TkkgWebsiteCanonicalIdSource.createCanonicalIdSource client
        |]
    metadataArray |> Map.ofArray


let writeToOutputFiles (outputFolder: string) (outputs: Outputs.Output list) : Result<unit, string> =
    try
        if Directory.Exists outputFolder then
            Directory.Delete(outputFolder, true)

        Directory.CreateDirectory(outputFolder) |> ignore

        outputs
        |> List.iter (fun output ->
            let filePath = Path.Combine(outputFolder, $"{output.Provider.Id}.json")
            let serialized = KassettenWechsler.Shared.Json.serialize output
            File.WriteAllText(filePath, serialized))
        Ok ()
    with
    | ex -> Error $"Failed to write output files: {ex.Message}"
    

/// <summary>
/// Validates the configured canonical ID source mappings and initializes the
/// canonical ID matchers required for the specified artists.
/// </summary>
/// <param name="artistShortnames">
/// The shortnames of the artists whose canonical ID matchers should be initialized.
/// </param>
/// <param name="artistToSourceMap">
/// Maps artist shortnames to the name of the canonical ID source they use.
/// Every source name referenced in this map must have a corresponding entry in
/// <paramref name="canonicalIdSourceGenerators"/>, regardless of whether the
/// artist appears in <paramref name="artistShortnames"/>.
/// </param>
/// <param name="canonicalIdSourceGenerators">
/// Maps canonical ID source names to asynchronous operations that create the
/// corresponding <see cref="Metadata.CanonicalIdMatcher"/>.
/// </param>
/// <returns>
/// A task that returns:
/// <list type="bullet">
/// <item>
/// <description>
/// <c>Ok</c> containing a map from each requested artist shortname to its
/// initialized <see cref="Metadata.CanonicalIdMatcher"/>.
/// </description>
/// </item>
/// <item>
/// <description>
/// <c>Error</c> containing one or more validation errors if any source referenced
/// by <paramref name="artistToSourceMap"/> has no corresponding generator, or if
/// initializing a matcher fails.
/// </description></item></list>
/// </returns>
let validateAndInitCanonicalIdSources (artistShortnames: string list) (artistToSourceMap: Map<string, string>) (canonicalIdSourceGenerators: Map<string, Task<Result<Metadata.CanonicalIdMatcher, string>>>)
    : Task<Result<Map<string,Metadata.CanonicalIdMatcher>,string list>> =
(*
    Turns this data (the `artistToSourceMap` parameter):
    ```
        "canonicalIdSource": {
                "ddf": "dmd",
                "ddfk": "dmd",
                "tkkg": "tkkg_website"
        }
    ```
    into a map that is basically the same but the "dmd", "tkkg_website", ... are replaced with the actual canonical id matcher
*)
    let artistShortnames = artistShortnames |> List.distinct
    let artistToSourceGenerator =
        artistToSourceMap
        |> Map.map (fun _ sourceName -> canonicalIdSourceGenerators |> Map.tryFind sourceName)
    
    // Validate the complete configuration before processing the requested artists.
    let missingSourceGenerators =
        artistToSourceMap
        |> Map.values
        |> Seq.distinct
        |> Seq.filter (canonicalIdSourceGenerators.ContainsKey >> not)
        |> Seq.toList

    let requiredSourceGenerators =
        artistToSourceGenerator
        |> Map.filter (fun key _ -> artistShortnames |> List.contains key)
        |> Map.map (fun _ v -> v.Value)
    
    let allSources = String.Join(", ", canonicalIdSourceGenerators |> Map.keys)
    let allTargets = String.Join(", ", artistShortnames)
    let applicableSourceNames = String.Join(", ", requiredSourceGenerators |> Map.toArray |> Array.map fst)
    AnsiConsole.MarkupLine($"Shortnames of all artists: [blue]%s{allTargets}[/]")
    AnsiConsole.MarkupLine($"Known canonical id sources: [blue]%s{allSources}[/]")
    AnsiConsole.MarkupLine($"Applicable sources: [blue]%s{applicableSourceNames}[/]")
    
    task {
        if missingSourceGenerators.IsEmpty then
            let! results =
                requiredSourceGenerators
                |> Map.toArray
                |> Array.map (fun (name, op) ->
                    task {
                        let! r = op
                        return Result.map (fun matcher -> name, matcher) r
                    })
                |> Task.WhenAll
            return results |> Array.sequenceResultA |> (Result.map Map.ofArray)
        else
            return Error [|"These source generators are missing: " + String.Join(", ", missingSourceGenerators)|]
    } |> TaskResult.mapError List.ofArray
    
    
let mergerCall (mergers: (Outputs.Output list -> Result<Outputs.Output list,string>) list) (items: Outputs.Output list) =
    mergers
    |> List.fold (fun acc merger -> Result.bind merger acc) (Ok items) 


[<EntryPoint>]
let main args =
    let writeInfo (message: string) =
        AnsiConsole.Markup message
    
    let writeOk () =
        AnsiConsole.MarkupLine(" ... [green]OK[/]")

    let writeWarning (message: string) =
        do AnsiConsole.MarkupLine(" ... [yellow]ERROR[/]")
        do AnsiConsole.WriteLine(message)
    
    use httpClient = new HttpClient()
    do httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
        "AppleWebKit/537.36 (KHTML, like Gecko) " +
        "Chrome/137.0.0.0 Safari/537.36")
        
    (taskResult {
        do "Trying to get cli arguments" |> writeInfo
        let! config = args |> Cli.fromCliArgument |> Result.mapError List.singleton
        let! retrievers = configureRetrievers httpClient config.SpotifyConfig config.TidalConfig |> TaskResult.mapError List.singleton
        do writeOk ()
        
        do "Trying to read source input file" |> writeInfo
        let! rawJson = config.InputFile |> readFileContent |> Result.mapError List.singleton
        do writeOk ()
        
        do "Trying to parse source input file" |> writeInfo
        let! (source : Inputs.Config) = rawJson |> parseInput |> Result.mapError List.singleton
        do writeOk ()
        
        do "Trying to read metadata input file" |> writeInfo
        let! rawJson = config.MetadataFile |> readFileContent |> Result.mapError List.singleton
        do writeOk ()
        
        do "Trying to parse metadata input file" |> writeInfo
        let! metadataConfig = rawJson |> parseMetadataInput |> Result.mapError List.singleton
        do writeOk ()
        
        do "Validating parsed input" |> writeInfo
        let! _ = match source |> Inputs.validateConfig with Some error -> Error [error] | _ -> Ok ()
        do writeOk ()
        
        // We want the creation time to be the same for all files so we define it here
        let creationDate = DateTime.Now
        let operation =
            AnsiConsole.Progress()
                .AutoClear(false)
                .HideCompleted(false)
                .Columns([|TaskDescriptionColumn() :> ProgressColumn; SpinnerColumn() :> ProgressColumn; ElapsedTimeColumn() :> ProgressColumn|])
                .StartAsync<Result<Outputs.Output list, string list>>(fun ctx -> (operate creationDate retrievers ctx source))
                
        let! items = operation
        
        do "Getting canonical id sources" |> writeInfo
        let! idSources =
            validateAndInitCanonicalIdSources
                (items |> List.collect (fun o -> o.Audiobooks |> List.map fst) |> List.map _.ShortName)
                metadataConfig.CanonicalIdSources
                (configureCanonicalIdSources httpClient)
        do writeOk()
        
        do "Initializing metadata mergers" |> writeInfo
        let! mergers = config.MetadataFile |> Merger.MetadataMerger.fromConfig idSources |> Result.mapError List.singleton
        do writeOk ()
        
        do $"Applying [blue]%i{mergers.Length}[/] merges" |> writeInfo
        let! merged = mergerCall mergers items |> Result.mapError List.singleton
        do writeOk ()
        
        do "Writing retrieved data to files" |> writeInfo
        let! _ = merged |> writeToOutputFiles config.OutputFolder |> Result.mapError List.singleton
        do writeOk ()
        
        return 0
    } |> TaskResult.defaultWith (fun errors ->
        let error = String.Join(Environment.NewLine, errors)
        do AnsiConsole.MarkupLine(" ... [red]ERROR[/]")
        do AnsiConsole.WriteLine(error)
        1)).GetAwaiter().GetResult()