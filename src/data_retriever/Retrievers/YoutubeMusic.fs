module KassettenWechsler.DataRetriever.Retrievers.YoutubeMusic

open System.Threading.Tasks
open System.Net.Http
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever

let retriever (client: HttpClient) (tkkg: Result<Snapshot.TkkgSnapshot.TkkgRecord list, string>) (s: Inputs.Source) : Task<Result<Intermediate.Artist * Outputs.Audiobook list, string>> =
    if not <| System.String.Equals(s.ProviderId, Constants.YoutubeProviderName, System.StringComparison.InvariantCultureIgnoreCase) then
        failwith $"YouTube Music provider was given a non-YouTube source, got '%s{s.ProviderId}' instead"

    match s.ContentId with
    | Constants.DdfSpotifyId
    | Constants.DdfkSpotifyId -> DreiMetaDaten.retriever client s
    | Constants.TkkgSpotifyId ->
        TkkgRetriever.retrieve Ids.ProviderUrlIds.ProviderKind.YoutubeMusic tkkg s
        |> Result.map (fun (artist, books) -> artist, AudiobookFilter.applySourceFilters s books)
        |> Task.FromResult
    | _ -> failwith $"Provider %s{s.ProviderId} does not support any other content than DDF, DDFK & TKKG. Got '%s{s.ContentId}' instead"
