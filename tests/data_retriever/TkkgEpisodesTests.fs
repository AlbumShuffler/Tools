module TkkgEpisodesTests

open Xunit
open FsUnit.Xunit
open KassettenWechsler.DataRetriever.Ids.ProviderUrlIds
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

let private record (number: int) : TkkgSnapshot.TkkgRecord =
    { Number = number
      Title = $"TKKG Folge %i{number}"
      Description = "Beschreibung"
      LinkfireUrl = None
      SpotifyUrl = None
      AppleMusicUrl = None
      AmazonMusicUrl = None
      DeezerUrl = None
      YoutubeMusicUrl = None
      LastChecked = None }

let private withLink (kind: ProviderKind) (url: string) (r: TkkgSnapshot.TkkgRecord) : TkkgSnapshot.TkkgRecord =
    match kind with
    | ProviderKind.Spotify -> { r with SpotifyUrl = Some url }
    | ProviderKind.AppleMusic -> { r with AppleMusicUrl = Some url }
    | ProviderKind.AmazonMusic -> { r with AmazonMusicUrl = Some url }
    | ProviderKind.Deezer -> { r with DeezerUrl = Some url }
    | ProviderKind.YoutubeMusic -> { r with YoutubeMusicUrl = Some url }

let private kindOf (name: string) : ProviderKind =
    match name with
    | "spotify" -> ProviderKind.Spotify
    | "apple" -> ProviderKind.AppleMusic
    | "amazon" -> ProviderKind.AmazonMusic
    | "deezer" -> ProviderKind.Deezer
    | _ -> ProviderKind.YoutubeMusic

let private albumKinds (built: TkkgEpisodes.Built) : ProviderKind list =
    built.Episodes |> List.collect (fun e -> e.Albums |> Map.keys |> List.ofSeq)

/// The link shapes found in the live records, with made-up ids.
[<Theory>]
[<InlineData("apple", "https://music.apple.com/album/1000000130", true)>]
[<InlineData("apple", "https://geo.itunes.apple.com/de/album/idid1000000202", false)>]
[<InlineData("spotify", "https://open.spotify.com/user/someone/playlist/0abcDEF151", false)>]
[<InlineData("amazon", "https://music.amazon.de/search/tkkg%20folge%20135?filter=IsLibrary", false)>]
[<InlineData("amazon", "https://music.amazon.com/artists/B000000229/tkkg", false)>]
[<InlineData("apple", "https://music.apple.com/de/album/folge-1/1000000001", true)>]
[<InlineData("amazon", "https://music.amazon.de/albums/B000000001", true)>]
[<InlineData("youtube", "https://music.youtube.com/browse/MPREb_abc001", true)>]
let ``a live link shape is kept or dropped with one warning`` (provider: string, url: string, kept: bool) =
    let kind = kindOf provider
    let built = TkkgEpisodes.build [ record 7 |> withLink kind url ]
    built.Episodes.Length |> should equal 1
    albumKinds built |> should equal (if kept then [ kind ] else [])
    built.Links[kind] |> should equal ({ NonNull = 1; Usable = (if kept then 1 else 0); Dropped = (if kept then 0 else 1) }: TkkgEpisodes.LinkCounts)
    built.Warnings.Length |> should equal (if kept then 0 else 1)
    if not kept then built.Warnings.Head |> should equal $"TKKG record 7: %s{displayName kind} link dropped, not a valid album link"

[<Theory>]
[<InlineData("spotify", "http://open.spotify.com/album/abc", "not an https URL")>]
[<InlineData("deezer", "not a url", "not an https URL")>]
[<InlineData("youtube", "https://music.youtube.com/playlist?list=OLAK5uy_abc", "not a music.youtube.com browse URL")>]
[<InlineData("youtube", "https://music.youtube.com/browse/MPREb_abc?si=1", "not a music.youtube.com browse URL")>]
[<InlineData("youtube", "https://music.youtube.com/browse/PLabc", "not a music.youtube.com browse URL")>]
[<InlineData("apple", "https://music.apple.com/album/some-title/1000000001", "not a valid album link")>]
let ``a dropped link names the record, the provider and the reason`` (provider: string, url: string, reason: string) =
    let kind = kindOf provider
    let built = TkkgEpisodes.build [ record 9 |> withLink kind url ]
    built.Warnings |> should equal [ $"TKKG record 9: %s{displayName kind} link dropped, %s{reason}" ]
    built.Episodes.Head.Albums.IsEmpty |> should equal true

let private liveLike =
    [ record 130 |> withLink ProviderKind.AppleMusic "https://music.apple.com/album/1000000130"
      record 135 |> withLink ProviderKind.AmazonMusic "https://music.amazon.de/search/tkkg%20folge%20135?filter=IsLibrary"
      record 149 |> withLink ProviderKind.AppleMusic "https://music.apple.com/album/1000000149"
      record 151 |> withLink ProviderKind.Spotify "https://open.spotify.com/user/someone/playlist/0abcDEF151" |> withLink ProviderKind.AppleMusic "https://music.apple.com/de/album/x/1000000151"
      record 166 |> withLink ProviderKind.AppleMusic "https://music.apple.com/album/1000000166"
      record 202 |> withLink ProviderKind.AppleMusic "https://geo.itunes.apple.com/de/album/idid1000000202" |> withLink ProviderKind.Spotify "https://open.spotify.com/album/Spot202"
      record 218 |> withLink ProviderKind.AppleMusic "https://music.apple.com/de/album/folge-218/1000000218" |> withLink ProviderKind.AmazonMusic "https://music.amazon.de/albums/B000000218"
      record 219 |> withLink ProviderKind.AppleMusic "https://music.apple.com/de/album/folge-219/1000000218"
      record 229 |> withLink ProviderKind.AmazonMusic "https://music.amazon.com/artists/B000000229/tkkg"
      record 230 |> withLink ProviderKind.AmazonMusic "https://music.amazon.de/albums/B000000230" ]

[<Fact>]
let ``the live defects give five warnings, drop no record and count the dropped links`` () =
    let built = TkkgEpisodes.build liveLike
    built.Episodes |> List.map _.Number |> should equal (liveLike |> List.map _.Number)
    built.Warnings.Length |> should equal 5
    built.Links[ProviderKind.AppleMusic] |> should equal ({ NonNull = 7; Usable = 4; Dropped = 3 }: TkkgEpisodes.LinkCounts)
    built.Links[ProviderKind.AmazonMusic] |> should equal ({ NonNull = 4; Usable = 2; Dropped = 2 }: TkkgEpisodes.LinkCounts)
    built.Links[ProviderKind.Spotify] |> should equal ({ NonNull = 2; Usable = 1; Dropped = 1 }: TkkgEpisodes.LinkCounts)
    built.Links[ProviderKind.Deezer] |> should equal ({ NonNull = 0; Usable = 0; Dropped = 0 }: TkkgEpisodes.LinkCounts)

[<Fact>]
let ``a conflicting id is dropped from both records and reported once`` () =
    let built = TkkgEpisodes.build liveLike
    let albumsOf number = (built.Episodes |> List.find (fun e -> e.Number = number)).Albums
    albumsOf 218 |> Map.containsKey ProviderKind.AppleMusic |> should equal false
    albumsOf 218 |> Map.containsKey ProviderKind.AmazonMusic |> should equal true
    albumsOf 219 |> Map.isEmpty |> should equal true
    built.Warnings |> should contain "TKKG records 218 and 219: Apple Music id 1000000218 is used by more than one record, dropped from all of them"

[<Fact>]
let ``a conflict is found while the conflicting records have other bad links`` () =
    let built =
        TkkgEpisodes.build
            [ record 1 |> withLink ProviderKind.Deezer "https://www.deezer.com/album/42" |> withLink ProviderKind.AmazonMusic "https://music.amazon.de/search/x"
              record 2 |> withLink ProviderKind.Deezer "https://www.deezer.com/album/42" |> withLink ProviderKind.Spotify "http://open.spotify.com/album/abc" ]
    built.Episodes |> List.forall (fun e -> e.Albums.IsEmpty) |> should equal true
    built.Warnings.Length |> should equal 3
    built.Warnings |> List.exists (fun w -> w.Contains "Deezer id 42 is used by more than one record") |> should equal true

[<Fact>]
let ``the same id on two providers of one record is not a conflict`` () =
    let built =
        TkkgEpisodes.build [ record 12 |> withLink ProviderKind.AppleMusic "https://music.apple.com/de/album/x/555" |> withLink ProviderKind.Deezer "https://www.deezer.com/album/555" ]
    built.Warnings |> List.isEmpty |> should equal true
    (built.Episodes.Head.Albums |> Map.keys |> List.ofSeq) |> should equal [ ProviderKind.AppleMusic; ProviderKind.Deezer ]

[<Fact>]
let ``a usable album keeps its id and the stored url`` () =
    let url = "https://music.apple.com/de/album/folge-1/1000000001?i=5"
    let album = (TkkgEpisodes.build [ record 1 |> withLink ProviderKind.AppleMusic url ]).Episodes.Head.Albums[ProviderKind.AppleMusic]
    album |> should equal ({ Id = "1000000001"; Url = url }: TkkgEpisodes.ProviderAlbum)

[<Fact>]
let ``no warning contains a url, a host or a query`` () =
    for warning in (TkkgEpisodes.build liveLike).Warnings do
        for fragment in [ "https://"; "http://"; "apple.com"; "amazon."; "spotify.com"; "?"; "filter=" ] do
            warning.Contains(fragment) |> should equal false
