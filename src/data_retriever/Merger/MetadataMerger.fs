module KassettenWechsler.DataRetriever.Merger.MetadataMerger

open System
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever
open FsToolkit.ErrorHandling
open System.Text.Json
open Spectre.Console


/// <summary>
/// Type definition for an audiobook merge function. The first parameter is the source and the second is the target
/// </summary>
type AudiobookMerger = {
    Operation: Outputs.Audiobook -> Outputs.Audiobook -> Outputs.Audiobook
    Description: string
}


/// <summary>
/// Takes a list of books as targets and a list of books as sources and a mapper that transforms provider-specific ids
/// into canonical ids. These ids are then used to merge the description of the source books into the target books.
/// Books without matches are silently ignored.
/// </summary>
/// <param name="toCanonicalId">Transforms the provider-specific id into a canonical id</param>
/// <param name="mergeFrom">Merge function that takes the source as the first parameter and the target as the second</param>
/// <param name="target">List of books to update</param>
/// <param name="source">List of books to update from</param>
let private mergeAudiobookList (toCanonicalId: Metadata.CanonicalIdMatcher) (mergeFrom: AudiobookMerger) (source: Outputs.Audiobook list) (target: Outputs.Audiobook list) =
    let map =
        source
        |> List.choose (fun a -> a.Id |> toCanonicalId |> Option.map (fun cId -> cId, a))
        |> Map.ofList
        
    let tryFindMatch (target: Outputs.Audiobook) =
        option {
            let! id = target.Id |> toCanonicalId
            return! map |> Map.tryFind id
        }

    let tryUpdate (target: Outputs.Audiobook) : Outputs.Audiobook =
        match target |> tryFindMatch with
        | Some matchingBook ->
            target |> mergeFrom.Operation matchingBook
        | None ->
            do printfn $"Did not find a match for %s{target.Name} with canonical id: %A{target.Id |> toCanonicalId}"
            target
    
    target
    |> List.map tryUpdate


let private mergeSingleOutput (toCanonicalId: Metadata.CanonicalIdMatcher) (merger: AudiobookMerger) (source: Outputs.Output) (target: Outputs.Output) =
    let mergedSourceBooks =
        source.Audiobooks
        |> List.collect snd
    
    AnsiConsole.WriteLine ()
    
    AnsiConsole.MarkupLine $"Applying merger: [blue]%s{merger.Description}[/]"
    AnsiConsole.MarkupLine $" -> selected source: [blue]%s{source.Provider.Id}[/]"
    AnsiConsole.MarkupLine $" -> target:          [blue]%s{target.Provider.Id}[/]"
    let updated =
        target.Audiobooks
        |> List.map (fun (artist, books) ->
                artist, books |> (mergeAudiobookList toCanonicalId merger mergedSourceBooks)
            )

    { target with Audiobooks = updated }


/// <summary>
/// Merges the description of the Output selected by the selector
/// into the other audiobooks. Uses the id metadata to match books
/// </summary>
/// <remarks>
/// This functions assumes that artist/playlist ids are unique across the providers.
/// While this might not be entirely true the developer thinks that the risk of duplicate
/// ids is negligible. 
/// </remarks>
let mergeAll
        (toCanonicalId: Metadata.CanonicalIdMatcher)
        (merger: AudiobookMerger)
        (sourceSelector: Outputs.Output list -> Outputs.Output)
        (targetSelector: Outputs.Output list -> Outputs.Output list)
        (outputs: Outputs.Output list)
        : Result<Outputs.Output list, string> =
    let source = outputs |> sourceSelector
    let targets = outputs |> List.except [source] |> targetSelector
    let others = outputs |> List.except (source :: targets)

    source ::
    others @
    (targets
    |> List.map (mergeSingleOutput toCanonicalId merger source))
    |> Ok


[<CLIMutable>]
type MergerDto = {
    From: string list
    To: string list
    Fields: string list
    ArtistShortname: string
}


/// <summary>
/// Validates that the fields the dto is configures with are known and creates updates functions
/// </summary>
/// <param name="dto"></param>
let createMergeFunctionsFromDto (dto: MergerDto) : Result<AudiobookMerger list, string> =
    let description =
        let fields = String.Join(", ", dto.Fields)
        let from = String.Join(", ", dto.From)
        let ``to`` = String.Join(", ", dto.To)
        $"Merges '%s{fields}' from '%s{from}' into '%s{``to``}'"

    let createMergeFunction (fieldName: string) : Result<AudiobookMerger, string> =
        let (op: Result<Outputs.Audiobook -> Outputs.Audiobook -> Outputs.Audiobook, string>) =
            match fieldName.ToLowerInvariant() with
            | "id" -> Error "Cannot use merger on id."
            | "name" -> Ok (fun a b -> { b with Name = a.Name })
            | "urltoopen" -> Error "Cannot use merger on UrlToOpen."
            | "images" -> Ok (fun a b -> { b with Images = a.Images })
            | "description" -> Ok (fun a b -> { b with Description = a.Description })
            | other -> Error $"Field '%s{other}' is unknown"
        op
        |> Result.map (fun operation -> { Operation = operation; Description = description })

    dto.Fields |> List.map createMergeFunction |> List.sequenceResultM


let createSourceSelector dto (outputs: Outputs.Output list) =
    seq {
        for providerId in dto.From do
            for output in outputs do
                if String.Equals(providerId, output.Provider.Id, StringComparison.InvariantCultureIgnoreCase) then
                    yield output
    }
    |> Seq.head


let createTargetSelector dto (outputs: Outputs.Output list) =
    outputs
    |> List.where (fun output -> dto.To |> List.exists (fun ``to`` -> String.Equals(``to``, output.Provider.Id, StringComparison.InvariantCultureIgnoreCase)))


let createMerger (toCanonicalId: Metadata.CanonicalIdSources) (dto: MergerDto) =
    result {
        let! merges = dto |> createMergeFunctionsFromDto
        
        let mergeOperations = merges |> List.map _.Operation
        let foldedOperations : Outputs.Audiobook -> Outputs.Audiobook -> Outputs.Audiobook =
            fun (source: Outputs.Audiobook) (destination: Outputs.Audiobook) ->
                mergeOperations
                |> List.fold (fun book merger -> merger source book) destination
        let descriptions = merges |> List.map _.Description
        let foldedDescriptions =
            String.Join(Environment.NewLine, descriptions)

        let foldedMerger = { Operation = foldedOperations; Description = foldedDescriptions }

        let sourceSelector = createSourceSelector dto

        // the targetSelector takes the sourceselector so it does not return the source if
        // ``to`` is "*" (= all)
        let targetSelector =
            fun (outputs: Outputs.Output list) ->
                let isNoInFrom (s: string) =
                    dto.From
                    |> List.exists (fun f -> String.Equals(f, s, StringComparison.InvariantCultureIgnoreCase))
                    |> not

                if dto.To |> List.contains "*" && dto.To.Length > 1 then
                    failwith "Cannot combine '*' with other provider ids"
                else
                    outputs
                    |> List.where (fun output -> output.Provider.Id |> isNoInFrom)
                
        let! matcher =
            toCanonicalId
            |> Map.tryFind dto.ArtistShortname
            |> Result.requireSome $"Could not find canonical id matcher for artist shortname: %s{dto.ArtistShortname}"
        
        let func =
            fun (outputs: Outputs.Output list) ->
                mergeAll
                    matcher
                    foldedMerger
                    sourceSelector
                    targetSelector
                    outputs

        return func
    }
    

let private deserializeFromCompleteConfig (config: string) =
    use doc = config |> JsonDocument.Parse
    doc
        .RootElement
        .GetProperty("merges")
        .Deserialize<MergerDto list>(Json.serializerOptions)
    

let fromConfig (toCanonicalId: Metadata.CanonicalIdSources) (filename: string) =
    if not <| System.IO.File.Exists(filename) then Error $"The given config file: '%s{filename}' does not exist"
    else
        try
            let content = System.IO.File.ReadAllText(filename)
            let result = content |> deserializeFromCompleteConfig
            
            result
            |> List.map (createMerger toCanonicalId)
            |> List.sequenceResultM
        with
        | exn -> Error $"Could not read/deserialize mergers portion of the metadata config file because: %s{exn.Message}"
            
