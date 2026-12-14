module KassettenWechsler.ElmGenerator.AlbumStorages

open System
open KassettenWechsler.Shared
open Scriban

type UnwrappedAudiobook = {
    Id: string
    Name: string
    UrlToOpen: string
    Images: Outputs.Image list
    Description: string
}

/// Escapes text for an Elm string literal: backslashes first, then double quotes.
/// Inside the triple-quoted literal of the template, an unescaped backslash is a compile error
/// and a trailing quote would end the literal early.
let escapeForElmString (text: string) =
    text.Replace("\\", "\\\\").Replace("\"", "\\\"")

let audiobookToUnwrapped (b: Outputs.Audiobook) : UnwrappedAudiobook =
    let description = b.Description |> Option.map escapeForElmString |> Option.toObj
    { Id = b.Id; Name = b.Name; UrlToOpen = b.UrlToOpen; Images = b.Images; Description = description }

type OutputTriple = {
    CreationDate: DateTime
    ArtistInfo: Outputs.ArtistInfo
    Audiobooks: UnwrappedAudiobook seq
}

type TemplateData = {
    ProviderName: string
    Outputs: OutputTriple seq
    ElmMultiLineQuote: string
}

let createAlbumStorage (output: Outputs.Output) =
    let dataPairs =
        output.Audiobooks
        |> Seq.toList
        |> List.map (fun (artist, audiobooks) -> {
                OutputTriple.CreationDate = output.CreationDate
                OutputTriple.ArtistInfo = artist
                OutputTriple.Audiobooks = audiobooks |> Seq.map audiobookToUnwrapped
            })
    {
        TemplateData.ProviderName = output.Provider.Id.Replace("_dmd", "")
        TemplateData.Outputs = dataPairs
        TemplateData.ElmMultiLineQuote = "\"\"\""
    }

let template = """
module AlbumStorage{{ provider_name | string.capitalizewords }} exposing (..)

import Array exposing(Array)
import Albums exposing (Album, ArtistInfo)
import ArtistIds exposing (ArtistId(..))
import AlbumIds exposing (AlbumId(..))
{{~ for output in outputs }}
artistInfo{{ output.artist_info.short_name | string.capitalize }} : ArtistInfo
artistInfo{{ output.artist_info.short_name | string.capitalize }} =
  { id = "{{ output.artist_info.id }}" |> ArtistId
  , name = "{{ output.artist_info.name }}" 
  , images = {{~ for image in output.artist_info.images }}
    {{ if for.first }}[{{ else }},{{ end }} { url = "{{ image.url }}", width = {{ image.width }}, height = {{ image.height }} } {{ end }}]
  , shortName = "{{ output.artist_info.short_name }}"
  , icon = "{{ output.artist_info.icon }}"
  , coverColorA = "{{ output.artist_info.cover_color_a }}"
  , coverColorB = "{{ output.artist_info.cover_color_b }}"
  , coverCenterX = {{ output.artist_info.cover_center_x }}
  , coverCenterY = {{ output.artist_info.cover_center_y }} 
  , altCoverCenterX = {{ if !output.artist_info.alt_cover_center_x }}Nothing{{ else }}{{ output.artist_info.alt_cover_center_x | string.replace "Some(" "Just " | string.replace ")" "" }}{{ end }} 
  , altCoverCenterY = {{ if !output.artist_info.alt_cover_center_y }}Nothing{{ else }}{{ output.artist_info.alt_cover_center_y | string.replace "Some(" "Just " | string.replace ")" "" }}{{ end }}
  , lastUpdated = "{{ output.creation_date | date.to_string "%F %R" }} MEZ/UTC+1"
  }

albumStorage{{ output.artist_info.short_name | string.capitalize }} : Array Album
albumStorage{{ output.artist_info.short_name | string.capitalize }} =
  [{{~ for book in output.audiobooks ~}}
    {{~ if !for.first }},{{ end }}
    { id = "{{ book.id }}" |> AlbumId
    , name = "{{ book.name | string.replace `"` `\"` }}"
    , urlToOpen = "{{ book.url_to_open }}"
    , description = {{ if book.description == null || book.description == empty }}Nothing{{ else }}Just {{ elm_multi_line_quote }}{{ book.description }}{{ elm_multi_line_quote }}{{ end }}
    , covers = [{{~ for image in book.images ~}}
        {{~ if !for.first }},{{ end }}
        { url = "{{ image.url }}"
        , width = {{ image.width }}
        , height = {{ image.height }} }{{~ end ~}}]
    }{{~ end ~}}]
  |> Array.fromList
{{ end }}
"""