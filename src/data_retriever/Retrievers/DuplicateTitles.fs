module KassettenWechsler.DataRetriever.Retrievers.DuplicateTitles

open System
open Spectre.Console
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever.Retrievers.Retrievers

/// One group of same-titled audiobooks that was collapsed into one.
type DroppedDuplicates = { Title: string; KeptId: string; DroppedIds: string list }

/// Kept audiobooks, one entry per collapsed title, and every audiobook dropped for having no title.
type TitleFilterResult = { Kept: Outputs.Audiobook list; Duplicates: DroppedDuplicates list; Untitled: Outputs.Audiobook list }

/// Pure. Drops audiobooks whose Name is null, empty or whitespace-only. Groups the rest by byte-identical
/// Name and keeps the ordinal-smallest Id of each group at the position of the title's first occurrence.
let removeDuplicateTitles (items: Outputs.Audiobook list) : TitleFilterResult =
    let untitled, titled = items |> List.partition (fun a -> String.IsNullOrWhiteSpace a.Name)
    let resolved =
        titled
        |> List.groupBy _.Name
        |> List.choose (fun (title, group) ->
            match group |> List.sortWith (fun a b -> String.CompareOrdinal(a.Id, b.Id)) with
            | [] -> None
            | [ kept ] -> Some (kept, None)
            | kept :: dropped -> Some (kept, Some { Title = title; KeptId = kept.Id; DroppedIds = dropped |> List.map _.Id }))
    { Kept = resolved |> List.map fst; Duplicates = resolved |> List.choose snd; Untitled = untitled }

/// Pure. Builds the warning text for one collapsed title. Has no markup.
let describe (source: Inputs.Source) (artist: Intermediate.Artist) (dropped: DroppedDuplicates) : string =
    let droppedIds = String.Join(", ", dropped.DroppedIds)
    $"Duplicate title on {source.ProviderId} for '{artist.Name}' (content {source.ContentId}): \"{dropped.Title}\" kept {dropped.KeptId}, dropped {droppedIds}"

/// Pure. Builds the warning text for one audiobook dropped for having no title. Has no markup.
let describeUntitled (source: Inputs.Source) (artist: Intermediate.Artist) (album: Outputs.Audiobook) : string =
    $"Album without title on {source.ProviderId} for '{artist.Name}' (content {source.ContentId}): dropped {album.Id}"

/// Runs the inner retriever. On Ok, removes untitled and duplicate-titled audiobooks and prints one warning
/// per untitled audiobook and per collapsed title. On Error, returns the result unchanged.
let withoutDuplicateTitles (retriever: Retriever) : Retriever =
    fun source ->
        task {
            match! retriever source with
            | Error _ as error -> return error
            | Ok (artist, items) ->
                let result = removeDuplicateTitles items
                let messages =
                    (result.Untitled |> List.map (describeUntitled source artist))
                    @ (result.Duplicates |> List.map (describe source artist))
                for message in messages do
                    AnsiConsole.MarkupLineInterpolated($"[yellow]WARNING[/] {message}")
                return Ok (artist, result.Kept)
        }
