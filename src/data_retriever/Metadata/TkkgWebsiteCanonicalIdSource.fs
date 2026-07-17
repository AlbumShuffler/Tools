module AlbumShuffler.DataRetriever.Metadata.TkkgWebsiteCanonicalIdSource

[<Literal>]
let identifier = "tkkg_website"

let toCanonicalId (input: string) : AlbumShuffler.DataRetriever.Ids.CanonicalId option =
    failwith "not implemented"


let createCanonicalIdSource () =
    // TODO: replace with actual content
    System.Threading.Tasks.Task.FromResult( Ok (fun _ -> None))
