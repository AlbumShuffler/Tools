module TkkgWebsiteCanonicalIdSourceTests

open Xunit
open FsUnit.Xunit
open KassettenWechsler.DataRetriever.Ids
open KassettenWechsler.DataRetriever.Ids.ProviderUrlIds
open KassettenWechsler.DataRetriever.Metadata
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

let private episode (number: int) (albums: (ProviderKind * string) list) : TkkgEpisodes.TkkgEpisode =
    { Number = number
      Title = $"TKKG Folge %i{number}"
      Description = "Beschreibung"
      Albums = albums |> List.map (fun (kind, id) -> kind, ({ Id = id; Url = $"https://example.invalid/%s{id}" }: TkkgEpisodes.ProviderAlbum)) |> Map.ofList }

let private fullEpisode =
    episode 241
        [ ProviderKind.Spotify, "SPOT241"
          ProviderKind.AppleMusic, "1241"
          ProviderKind.AmazonMusic, "B0AMZ241"
          ProviderKind.Deezer, "9241"
          ProviderKind.YoutubeMusic, "MPREb_la82gzBUhXv" ]

[<Fact>]
let ``the identifier is tkkg_website`` () =
    TkkgWebsiteCanonicalIdSource.identifier |> should equal "tkkg_website"

[<Fact>]
let ``the matcher maps every provider album id of an episode to its number`` () =
    let matcher = TkkgWebsiteCanonicalIdSource.toCanonicalId [ fullEpisode ]
    for id in [ "SPOT241"; "1241"; "B0AMZ241"; "9241"; "MPREb_la82gzBUhXv" ] do
        matcher id |> should equal (Some (CanonicalId 241))

[<Fact>]
let ``an unknown id gives none`` () =
    TkkgWebsiteCanonicalIdSource.toCanonicalId [ fullEpisode ] "UNKNOWN" |> should equal None

[<Fact>]
let ``no episodes give a matcher that matches nothing`` () =
    TkkgWebsiteCanonicalIdSource.toCanonicalId [] "SPOT241" |> should equal None

[<Fact>]
let ``an episode without albums contributes nothing`` () =
    let matcher = TkkgWebsiteCanonicalIdSource.toCanonicalId [ episode 5 []; fullEpisode ]
    matcher "SPOT241" |> should equal (Some (CanonicalId 241))

[<Fact>]
let ``the same id on one episode from two providers maps to that episode`` () =
    let twice = episode 12 [ ProviderKind.AppleMusic, "555"; ProviderKind.Deezer, "555" ]
    TkkgWebsiteCanonicalIdSource.toCanonicalId [ twice ] "555" |> should equal (Some (CanonicalId 12))
