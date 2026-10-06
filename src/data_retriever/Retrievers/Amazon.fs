module KassettenWechsler.DataRetriever.Retrievers.Amazon

open System.Threading.Tasks
open System.Net.Http
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever

let retriever (client: HttpClient) (tkkg: Result<Snapshot.TkkgSnapshot.TkkgRecord list, string>) (s: Inputs.Source) : Task<Result<Intermediate.Artist * Outputs.Audiobook list, string>> =
    if not <| System.String.Equals(s.ProviderId, Constants.AmazonProviderName, System.StringComparison.InvariantCultureIgnoreCase) then
        failwith $"Apple provider was given a non-Amazon source, got '%s{s.ProviderId}' instead"

    match s.ContentId with
    | Constants.DdfSpotifyId
    | Constants.DdfkSpotifyId -> DreiMetaDaten.retriever client s
    | Constants.TkkgSpotifyId ->
        TkkgRetriever.retrieve Ids.ProviderUrlIds.ProviderKind.AmazonMusic tkkg s
        |> Result.map (fun (artist, books) -> artist, AudiobookFilter.applySourceFilters s books)
        |> Task.FromResult
    | _ -> failwith $"Provider %s{s.ProviderId} does not support any other content than DDF, DDFK & TKKG. Got '%s{s.ContentId}' instead"
