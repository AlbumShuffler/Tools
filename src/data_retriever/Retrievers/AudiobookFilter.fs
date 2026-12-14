module KassettenWechsler.DataRetriever.Retrievers.AudiobookFilter

open KassettenWechsler.Shared

/// <summary>
/// Removes all items from the list that should be excluded according to the filters
/// </summary>
/// <param name="idsToIgnore">Ids to discard</param>
/// <param name="titlesToIgnore">List of strings, each item that contains any of the strings in its name will be removed</param>
/// <param name="items">Items to filter</param>
let filterItems (idsToIgnore: string list) (titlesToIgnore: string list) (items: Outputs.Audiobook list) : Outputs.Audiobook list =
    items
    |> List.where (fun album ->
            (idsToIgnore |> List.contains album.Id = false) &&
            (not <| (titlesToIgnore |> List.exists (fun toIgnore -> album.Name.Contains(toIgnore))))
        )


let applySourceFilters (source: Inputs.Source) (items: Outputs.Audiobook list) : Outputs.Audiobook list =
    filterItems source.IgnoreIds source.ItemNameFilter items
