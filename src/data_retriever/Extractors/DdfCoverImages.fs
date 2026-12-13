module KassettenWechsler.DataRetriever.Extractors.DdfCoverImages

open System
open KassettenWechsler.DataRetriever
open KassettenWechsler.Shared
open FsToolkit.ErrorHandling


(*
    This extractor retrieves DDF covers from one of the providers.
    Can work on any non-DMD provider.
*)

type CanonicalDdfImages = {
    Id: Ids.CanonicalId
    Images: Outputs.Image list
}

/// <summary>
/// Retrieves DDF covers from one of the providers. Can work on any non-DMD provider.
/// Accepts a prioritized list of source names. If none of the prioritized sources are found, it will try to find a non-DMD provider.
/// </summary>
/// <param name="prioritizedSourceNames"></param>
/// <param name="toCanonicalId">Mapper that takes a provider-specific id and returns a canonical (dmd) id</param>
/// <param name="outputs"></param>
let getDdfImages (prioritizedSourceNames: string list) (toCanonicalId: string -> Ids.CanonicalId option) (outputs: Outputs.Output list) =
    option {
        let! source = 
            prioritizedSourceNames
            |> List.tryPick (fun source -> outputs |> List.tryFind (fun o -> source = o.Provider.Id))
            // if none of the prioritized providers are found, try to find a non-DMD provider
            |> Option.orElse (outputs |> List.tryFind (fun o -> not <| o.Provider.Id.ToLowerInvariant().Contains(Constants.ExternalSuffix)))
    
        let! books =
            source.Audiobooks
            |> List.tryFind (fun (artist, _) -> String.Equals(artist.Id, "ddf", StringComparison.InvariantCultureIgnoreCase))
            |> Option.map snd
        
        let images =
            books
            |> List.choose (fun book ->
                    book.Id
                    |> toCanonicalId
                    |> Option.map (fun id -> { Id = id; Images = book.Images })
                )

        return source.Provider.Name, images
    }
    