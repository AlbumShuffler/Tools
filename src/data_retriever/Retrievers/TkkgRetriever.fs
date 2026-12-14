module KassettenWechsler.DataRetriever.Retrievers.TkkgRetriever

open System
open FsToolkit.ErrorHandling
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever
open KassettenWechsler.DataRetriever.Ids
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

let createPredefinedTkkgArtist contentId =
    let coverArt =
        { Outputs.Image.Url = "https://image-cdn-ak.spotifycdn.com/image/ab67706c0000da8474b24948e58929c727c4d642"
          Outputs.Image.Height = 300
          Outputs.Image.Width = 300 }
    { Intermediate.Artist.Id = contentId
      Intermediate.Artist.Name = "TKKG"
      Intermediate.Artist.Images = [ coverArt ] }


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


/// <summary>
/// Maps all records of the snapshot for one provider. Filters are applied by the caller.
/// </summary>
let retrieve (kind: ProviderUrlIds.ProviderKind) (snapshot: Result<TkkgSnapshot.TkkgRecord list, string>) (source: Inputs.Source)
    : Result<Intermediate.Artist * Outputs.Audiobook list, string> =
    snapshot
    |> Result.bind (fun records ->
        records
        |> List.map (toAudiobook kind)
        |> List.sequenceResultA
        |> Result.mapError (fun errors -> String.Join(Environment.NewLine, errors))
        |> Result.map (List.choose id))
    |> Result.map (fun books -> source.ContentId |> createPredefinedTkkgArtist, books)
