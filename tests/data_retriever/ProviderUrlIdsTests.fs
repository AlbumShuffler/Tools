module ProviderUrlIdsTests

open Xunit
open FsUnit.Xunit
open KassettenWechsler.DataRetriever.Ids.ProviderUrlIds

[<Fact>]
let ``spotify album link gives the album id and ignores query and fragment`` () =
    extractId ProviderKind.Spotify "https://open.spotify.com/album/4aawyAB9vmqN3uQ7FjRGTy?si=abc#x"
    |> should equal (Some "4aawyAB9vmqN3uQ7FjRGTy")

[<Fact>]
let ``spotify rejects http, host lookalikes, artist and playlist paths and bad charset`` () =
    extractId ProviderKind.Spotify "http://open.spotify.com/album/abc123" |> should equal None
    extractId ProviderKind.Spotify "https://open.spotify.com.evil.net/album/abc123" |> should equal None
    extractId ProviderKind.Spotify "https://evil-open.spotify.com/album/abc123" |> should equal None
    extractId ProviderKind.Spotify "https://open.spotify.com/artist/abc123" |> should equal None
    extractId ProviderKind.Spotify "https://open.spotify.com/playlist/abc123" |> should equal None
    extractId ProviderKind.Spotify "https://open.spotify.com/album/abc-123" |> should equal None

[<Fact>]
let ``modern apple link takes the trailing numeric id and ignores the track parameter`` () =
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/album/some-title/1234567890?i=987"
    |> should equal (Some "1234567890")
    extractId ProviderKind.AppleMusic "https://geo.music.apple.com/de/album/some-title/1234567890"
    |> should equal (Some "1234567890")

[<Fact>]
let ``legacy itunes apple link strips the id prefix`` () =
    extractId ProviderKind.AppleMusic "https://geo.itunes.apple.com/de/album/x/id123?i=4"
    |> should equal (Some "123")

[<Fact>]
let ``legacy itunes apple link without the id prefix is rejected`` () =
    extractId ProviderKind.AppleMusic "https://geo.itunes.apple.com/de/album/x/123" |> should equal None

[<Fact>]
let ``apple rejects a non numeric id and an artist path`` () =
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/album/some-title/abc" |> should equal None
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/artist/some-name/1234" |> should equal None

[<Fact>]
let ``amazon accepts the albums path and rejects artist paths`` () =
    extractId ProviderKind.AmazonMusic "https://music.amazon.de/albums/B0ABC123" |> should equal (Some "B0ABC123")
    extractId ProviderKind.AmazonMusic "https://music.amazon.com/albums/B0ABC123?marketplaceId=x" |> should equal (Some "B0ABC123")
    extractId ProviderKind.AmazonMusic "https://music.amazon.de/artists/B0ABC123" |> should equal None

[<Fact>]
let ``deezer accepts a locale segment and rejects non numeric ids`` () =
    extractId ProviderKind.Deezer "https://www.deezer.com/en/album/123456" |> should equal (Some "123456")
    extractId ProviderKind.Deezer "https://www.deezer.com/album/abc" |> should equal None

[<Fact>]
let ``a url on the host of another provider is rejected`` () =
    extractId ProviderKind.Spotify "https://www.deezer.com/album/123456" |> should equal None
    extractId ProviderKind.Deezer "not a url" |> should equal None

[<Fact>]
let ``the id must be the segment directly after the album marker`` () =
    extractId ProviderKind.Spotify "https://open.spotify.com/album/4aawyAB9vmqN3uQ7FjRGTy/extra" |> should equal None
    extractId ProviderKind.Spotify "https://open.spotify.com/album/ABC/track/XYZ" |> should equal None
    extractId ProviderKind.Spotify "https://open.spotify.com/user/album/playlist/PLX" |> should equal None
    extractId ProviderKind.Spotify "https://open.spotify.com/album/album" |> should equal None

[<Fact>]
let ``apple accepts the id after the slug or directly after the marker and rejects a track segment`` () =
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/album/x/123/track/456" |> should equal None
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/album/x/123/track" |> should equal None
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/album/123/track/456" |> should equal None
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/album/1234567890" |> should equal (Some "1234567890")
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/album/x/123?i=456" |> should equal (Some "123")

[<Fact>]
let ``legacy itunes link needs the id prefix at the id position`` () =
    extractId ProviderKind.AppleMusic "https://geo.itunes.apple.com/de/album/x/id123/track/456" |> should equal None
    extractId ProviderKind.AppleMusic "https://geo.itunes.apple.com/de/album/id123" |> should equal (Some "123")

[<Fact>]
let ``deezer rejects a track number after the album id`` () =
    extractId ProviderKind.Deezer "https://www.deezer.com/en/album/123456/5" |> should equal None
    extractId ProviderKind.Deezer "https://www.deezer.com/en/album/123456" |> should equal (Some "123456")

[<Fact>]
let ``amazon takes the segment after the albums marker, even inside an artist path`` () =
    extractId ProviderKind.AmazonMusic "https://music.amazon.de/artists/X/albums/B0XYZ" |> should equal (Some "B0XYZ")
    extractId ProviderKind.AmazonMusic "https://music.amazon.de/albums/B0XYZ/extra" |> should equal None

[<Fact>]
let ``a leading zero is kept because the design charset allows it for spotify`` () =
    extractId ProviderKind.Spotify "https://open.spotify.com/album/0123" |> should equal (Some "0123")

[<Fact>]
let ``apple and deezer reject a numeric id with a leading zero`` () =
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/album/0123" |> should equal None
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/album/some-title/0123" |> should equal None
    extractId ProviderKind.AppleMusic "https://geo.itunes.apple.com/de/album/x/id0123" |> should equal None
    extractId ProviderKind.Deezer "https://www.deezer.com/album/0123" |> should equal None
    extractId ProviderKind.Deezer "https://www.deezer.com/en/album/0123" |> should equal None

[<Fact>]
let ``apple album link with a track query gives the album id`` () =
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/album/some-title/1234567890?i=987"
    |> should equal (Some "1234567890")

[<Fact>]
let ``apple album link with slug and id gives the id`` () =
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/album/some-title/1234567890" |> should equal (Some "1234567890")

[<Fact>]
let ``apple rejects a numeric id in the slug position followed by a second numeric segment`` () =
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/album/1234567890/987" |> should equal None

[<Fact>]
let ``apple rejects a song link where the album marker is not after the country code`` () =
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/song/album/987" |> should equal None
    extractId ProviderKind.AppleMusic "https://music.apple.com/de/song/some-title/album/987" |> should equal None

[<Fact>]
let ``youtube browse link gives the full MPREb token and ignores query and fragment`` () =
    extractId ProviderKind.YoutubeMusic "https://music.youtube.com/browse/MPREb_la82gzBUhXv?si=abc#x"
    |> should equal (Some "MPREb_la82gzBUhXv")

[<Fact>]
let ``youtube rejects the playlist form, http, lookalike hosts, bad ids and extra segments`` () =
    extractId ProviderKind.YoutubeMusic "https://music.youtube.com/playlist?list=OLAK5uy_abc" |> should equal None
    extractId ProviderKind.YoutubeMusic "http://music.youtube.com/browse/MPREb_abc" |> should equal None
    extractId ProviderKind.YoutubeMusic "https://music.youtube.com.evil.net/browse/MPREb_abc" |> should equal None
    extractId ProviderKind.YoutubeMusic "https://www.youtube.com/browse/MPREb_abc" |> should equal None
    extractId ProviderKind.YoutubeMusic "https://music.youtube.com/browse/" |> should equal None
    extractId ProviderKind.YoutubeMusic "https://music.youtube.com/browse/MPREb_abc/extra" |> should equal None
    extractId ProviderKind.YoutubeMusic "https://music.youtube.com/browse/UC123" |> should equal None
    extractId ProviderKind.YoutubeMusic "https://music.youtube.com/browse/MPREb_ab%24c" |> should equal None

[<Fact>]
let ``apple accepts an album id without a country code but not the slug form without one`` () =
    extractId ProviderKind.AppleMusic "https://music.apple.com/album/1234567890" |> should equal (Some "1234567890")
    extractId ProviderKind.AppleMusic "https://music.apple.com/album/some-title/1234567890" |> should equal None
    extractId ProviderKind.AppleMusic "https://music.apple.com/album/0123" |> should equal None

[<Fact>]
let ``legacy itunes link with a doubled id prefix is rejected`` () =
    extractId ProviderKind.AppleMusic "https://geo.itunes.apple.com/de/album/idid1245097655" |> should equal None
