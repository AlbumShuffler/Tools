module AlbumShuffler.DataRetriever.Retrievers.YoutubeMusic

open System.Threading.Tasks
open System.Net.Http
open AlbumShuffler.Shared
open AlbumShuffler.DataRetriever

let retriever (client: HttpClient) (s: Inputs.Source) : Task<Result<Intermediate.Artist * Outputs.Audiobook list, string>> =
    match s.ContentId with
    | Constants.DdfSpotifyId
    | Constants.DdfkSpotifyId -> DreiMetaDaten.retriever client s
    | _ -> failwith $"Provider %s{s.ProviderId} does not support any other content than DDF & DDFK. Got '%s{s.ContentId}' instead"
