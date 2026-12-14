module KassettenWechsler.DataRetriever.Metadata.DmdCanonicalIdSource

open System.Net.Http
open System.Threading.Tasks
open FsToolkit.ErrorHandling
open KassettenWechsler.DataRetriever.Retrievers
open KassettenWechsler.DataRetriever.Ids

[<Literal>]
let identifier = "dmd"

let (=?=) (s: string) (opt: string option) =
    match opt with
    | Some value -> s = value
    | None -> false

let toCanonicalId (ids: DreiMetaDaten.Ids list) (input: string) : KassettenWechsler.DataRetriever.Ids.CanonicalId option =
    let doesMatchAnyId (m: DreiMetaDaten.Ids) =
        input =?= m.AmazonMusic ||
        input =?= m.AppleMusic ||
        input =?= m.Deezer ||
        input =?= m.Spotify ||
        input =?= m.YouTubeMusic
        
    let applicable = ids |> List.where doesMatchAnyId
    
    if applicable.IsEmpty then None
    else if applicable.Length = 1 then Some (applicable.Head.Dreimetadaten |> CanonicalId.create)
    else failwith $"Matching metadata by id reported %i{applicable.Length} matches for id %s{input}"


let createCanonicalIdSource (client: HttpClient) : Task<Result<CanonicalIdMatcher, string>> =
    taskResult {
        let! ddf = (client |> DreiMetaDaten.getAllDdfAlbums) ()
        let! ddfk = (client |> DreiMetaDaten.getAllDdfKAlbum) ()
        let allAlbums = ddf @ ddfk
        let ids =
            allAlbums
            |> List.map _.Ids
        return toCanonicalId ids
    }

