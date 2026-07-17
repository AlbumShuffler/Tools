module AlbumShuffler.DataRetriever.Retrievers.TkkgRetriever

open System
open System.Linq
open System.Net.Http
open System.Threading.Tasks
open System.Text.RegularExpressions
open FsToolkit.ErrorHandling
open HtmlAgilityPack
open AlbumShuffler.Shared
open AlbumShuffler.DataRetriever

(*
    This is a dedicated retriever for a single artist.
    It provides:
    - descriptions for each audiobook
    - canonical id source
    - links for Amazon Music & Apple Music
*)

type TkkgMetadata = {
    Title: string
    Number: int option 
    Description: string
    AppleLink: string option
    AmazonLink: string option
    SpotifyLink: string option
    DeezerLink: string option
}


type TkkgIds = {
    AppleId: string option
    AmazonId: string option
    SpotifyId: string option
    DeezerId: string option
}


let startMarker = "<!-- DO NOT REMOVE THIS COMMENT: LIST START -->"
let endMarker = "<!-- DO NOT REMOVE THIS COMMENT: LIST END -->"


let tryGetChildNode (selector: string) (node: HtmlNode) =
    let possiblyNodes =
        let temp = selector |> node.SelectNodes
        if isNull temp then []
        else temp |> List.ofSeq
 
    match possiblyNodes with
    | [] -> None
    | [single] -> Some (single.InnerText |> System.Net.WebUtility.HtmlDecode)
    | multiple ->
        failwith $"Found %i{multiple.Length} child nodes where a single one was expected!" 


let tryGetThreeDigitNumber (input: string) : int option =
    let pattern = @"\b(\d{3})\b"
    let m = Regex.Match(input, pattern)

    if m.Success then
        Some (int m.Groups[1].Value)
    else
        None
 

let buildStringFromOptions (options: string option list) : string =
    options |> List.choose id |> (fun strings -> String.Join(' ', strings))


let tryParseTkkg (title: string option) (number: int option) (description: string option) (links: string list) =
    match title, description, number with
    | Some t, None, Some n -> Error $"Could not fully parse %s{t} (%i{n}) because the description is missing."
    | Some t, None, None -> Error $"Could not fully parse %s{t} because the description is missing."
    | None, Some _, Some n -> Error $"Could not parse (%i{n}) because the title is missing."
    | None, Some d, None -> Error $"Could not parse UNKNOWN EPISODE  because the title is missing, description: %s{d}"
    | None, None, Some n -> Error $"Could not parse (%i{n}) because title and description are missing." 
    | None, None, None -> Error "Could not parse UNKNOWN EPISODE because title and description are missing."
    | Some t, Some d, _ ->
        // The page contains some olf itunes links that are automatically converted to Apple Music links on the fly
        let apple = links |> List.tryFind (fun l -> l.StartsWith("https://geo.music.apple.com/") || l.StartsWith("https://music.apple.com") || l.StartsWith("https://geo.itunes.apple.com/"))
        let deezer = links |> List.tryFind _.StartsWith("https://www.deezer.com")
        let amazon = links |> List.tryFind (fun l -> l.StartsWith("https://music.amazon.com") || l.StartsWith("https://music.amazon.de"))
               
        let spotify = links |> List.tryFind _.StartsWith("https://open.spotify.com")
        { Title = t
          Number = number
          Description = d
          AppleLink = apple
          AmazonLink = amazon
          DeezerLink = deezer
          SpotifyLink = spotify } |> Ok


let tryGetLinksFromLinkfire (client: HttpClient) (url: string) =
    let extractLinkFromPlayNowNode (node: HtmlNode) : string =
        let container =
            node.SelectSingleNode("./ancestor::div[contains(@class, 'music-service-list__content')][1]")
        let img =
            container.SelectSingleNode(".//img")
        img.GetAttributeValue("longdesc", "")
    
    task {
        let! raw = url |> client.GetStringAsync
        let doc = HtmlDocument() 
        do doc.LoadHtml(raw)

        // lnk.to has an unknown rate limit so we wait after each request
        do! Task.Delay(5000)
        
        let nodes =
            doc
                .DocumentNode
                .SelectNodes(".//span[@data-test='music-service-item-button-label']")
        
        return 
            if nodes |> isNull then []
            else 
                nodes
                |> Seq.map extractLinkFromPlayNowNode 
                |> List.ofSeq 
    }
 
         
let tryGetLinksFromDetailsNode (client: HttpClient) (node: HtmlNode) =
    task { 
        match node.SelectSingleNode("//span[normalize-space(.)='Jetzt anhören']") with
        | null -> 
            return  
                node.SelectNodes(".//a")
                |> Seq.choose (fun a ->
                    let href = a.GetAttributeValue("href", null)
                    if isNull href then None else Some href) 
                |> List.ofSeq
                // Exclude napster because it no longer exists as a music service.
                // Exclude www.amazon.de because those are links to buy stuff on 
                |> List.where (fun link -> (not <| link.Contains("napster")) && (not <| link.Contains("www.amazon.de")))
        | n ->
            let href = n.ParentNode.GetAttributeValue("href", null)
            if isNull href then return failwith "The page contains a 'Jetzt hören' button but we could not extract the link"
            else 
                return! (href |> (tryGetLinksFromLinkfire client))
    } 


let tryParseNode (client: HttpClient) (node: HtmlNode) =
    task { 
        let title = node |> tryGetChildNode ".//h3" 
        let number = node |> tryGetChildNode ".//h4" |> Option.bind tryGetThreeDigitNumber
        let description = node |> tryGetChildNode ".//h5[normalize-space(text())='Inhalt']/following-sibling::p[1]"
        let! links = node |> tryGetLinksFromDetailsNode client
        return tryParseTkkg title number description links
    } 


/// <summary>
/// Extracts the content of a TKKG page load. The relevant content is sandwiched between a dedicated start and end markers
/// </summary>
let extractContent (index: int) (page: string) =
    let startIndex = page.IndexOf(startMarker)
    if startIndex = -1 then Error [$"Could not find start marker for page index %i{index}"]
    else
        let pageWithoutUpper = page.Substring(startIndex + startMarker.Length).Trim()
        let endIndex = pageWithoutUpper.IndexOf(endMarker)
        if endIndex = -1 then Error [$"Could not find end marker for page index %i{index}"]
        else Ok (pageWithoutUpper.Substring(0, endIndex).Trim())


let rec private tryGetString (client: HttpClient) (counter: int) (url: string) : Task<string> =
    task {
        try
            return! url |> client.GetStringAsync
        with
        | exn ->
            let error = $"""
Could not download data from: %s{url}
Inner exception:
%s{exn.Message}
"""
            if counter = 5 then return failwith error
            else
                let! _ = Task.Delay(5000)
                return! (tryGetString client (counter + 1) url)
    }


let rec private step (client: HttpClient) index acc (errors: string list) =
    let download = tryGetString client
    taskResult {
        let! page = $"https://www.tkkg.de/produkte/hoerspiele?page=%i{index}" |> download 0
        let! content = page |> extractContent index
        let doc = HtmlDocument()
        do doc.LoadHtml(content)

        let nodes =
            let details = doc.DocumentNode.SelectNodes("//div[starts-with(@id, 'detail')]")
            if details |> isNull || details.Count = 0 then []
            else details |> List.ofSeq

        if nodes.Length = 0 && errors.IsEmpty then return! Ok acc
        elif nodes.Length = 0 then return! Error errors
        else
            let! mapped =
                nodes
                |> List.map (tryParseNode client)
                |> Array.ofList
                |> Task.WhenAll
                |> Task.map List.ofArray

            match mapped |> List.sequenceResultA with
            | Ok metadata -> return! step client (index + 1) (metadata @ acc) errors
            | Error additionalErrors -> return! step client (index + 1) acc (additionalErrors @ errors)
    }

let parseTkkgPage (client: HttpClient) : unit -> Task<Result<TkkgMetadata list, string list>> =
    let once = lazy (step client 0 [] [])
    fun () -> once.Value


(*
let parseTkkgPage =
    let mutable metadataCache = []
    
    let rec step (client: HttpClient) index (acc: TkkgMetadata list) (errors: string list) : Task<Result<TkkgMetadata list, string list>> =
        taskResult {
            let! page = client.GetStringAsync($"https://www.tkkg.de/produkte/hoerspiele?page=%i{index}")
            let! content = page |> extractContent index
            let doc = HtmlDocument()
            do doc.LoadHtml(content)
    
            let nodes = 
                let details = doc.DocumentNode.SelectNodes("//div[starts-with(@id, 'detail')]")
                if details |> isNull || details.Count = 0 then []
                else details |> List.ofSeq
            
            if nodes.Length = 0 && errors.IsEmpty then return! Ok acc
            elif nodes.Length = 0 then return! Error errors
            else 
                let! mapped =
                    nodes
                    |> List.map (tryParseNode client)
                    |> Array.ofList 
                    |> Task.WhenAll
                    |> Task.map List.ofArray
                
                match mapped |> List.sequenceResultA with
                | Ok metadata ->
                    let newAcc = metadata @ acc 
                    return! step client (index + 1) newAcc errors
                | Error additionalErrors ->
                    // No need to update the metadata list since we will only return the errors
                    let newErrors = additionalErrors @ errors
                    return! step client (index + 1) acc newErrors
        } 
 
    fun (client: HttpClient) ->
        if metadataCache.IsEmpty then
            step client 1 [] []
            |> Task.map
                (Result.bind
                    (fun items -> 
                        if items.IsEmpty then Error ["Did not parse any TKKG metadata, this needs to be investigated!"]
                        else
                            do metadataCache <- items
                            Ok items))
        else
            Task.FromResult(Ok metadataCache)
*)


let createPredefinedTkkgArtist contentId = 
    let coverArt =
        { Outputs.Image.Url = "https://image-cdn-ak.spotifycdn.com/image/ab67706c0000da8474b24948e58929c727c4d642"
          Outputs.Image.Height = 300
          Outputs.Image.Width = 300 }
    { Intermediate.Artist.Id = contentId
      Intermediate.Artist.Name = "TKKG"
      Intermediate.Artist.Images = [ coverArt ] }
     
     
let parseTkkgIdsFromMetadata (meta: TkkgMetadata): TkkgIds =
    let spotifyId =
        meta.SpotifyLink
        |> Option.map _.Split("/", StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
        |> Option.map Array.last 

    let deezerId =
        meta.DeezerLink
        |> Option.map _.Split("/", StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
        |> Option.map Array.last 

    let amazonId =
        option { 
            let! link = meta.AmazonLink
            return
                link.Split("/", StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
                |> Array.last 
                |> _.Split("&", StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
                |> Array.head
        }

    let appleId =
        // old itunes links 
        if meta.AppleLink |> Option.map _.Contains("itunes") |> Option.defaultValue false then
            option {
                let! link = meta.AppleLink
                let last =
                    link.Split("/", StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
                    |> Array.last
                return 
                    last
                    .Split("?", StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
                    .First()
                    .Substring(2) // ids are prefixed with 'id'
            } 
        // modern apple music links 
        else
            meta.AppleLink
            |> Option.map _.Split("/", StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
            |> Option.map Array.last
         
    { AppleId = appleId
      AmazonId = amazonId
      DeezerId = deezerId
      SpotifyId = spotifyId }
 

let mapTkkgMetadataToAudiobook (source: Inputs.Source) (meta: TkkgMetadata) : Result<Outputs.Audiobook, string> =
    let ids = meta |> parseTkkgIdsFromMetadata
 
    let applicableId, applicableLink =
        match source.ProviderId with
        | Constants.AmazonProviderName -> ids.AmazonId, meta.AmazonLink
        | Constants.AppleProviderName -> ids.AppleId, meta.AppleLink
        | other -> failwith $"Provider '%s{other}' is not supported by the TKKG retriever, only Amazon Music and Apple Music are supported" 
    match applicableId, applicableLink with 
    | Some i, Some l -> 
        { Outputs.Audiobook.Id = i
          Outputs.Audiobook.Name = meta.Title
          Outputs.Audiobook.UrlToOpen = l
          Outputs.Audiobook.Images = [] 
          Outputs.Audiobook.Description = Some meta.Description 
        } |> Ok
    | None, None -> Error $"Cannot map %s{meta.Title} (%A{meta.Number}) to provider %s{source.ProviderId} because id and url are missing"
    | Some _, None -> Error $"Cannot map %s{meta.Title} (%A{meta.Number}) to provider %s{source.ProviderId} because the id is missing"
    | None, Some _ -> Error $"Cannot map %s{meta.Title} (%A{meta.Number}) to provider %s{source.ProviderId} because the url is missing"


/// <summary>
/// Retrieves all TKKG data from the official TKKG web presence
/// </summary>
let retriever (client: HttpClient) (source: Inputs.Source) : Task<Result<Intermediate.Artist * Outputs.Audiobook list, string>> =
    taskResult {
        let! metadata =
            ()
            |> parseTkkgPage client
            |> TaskResult.mapError (fun errors -> String.Join(Environment.NewLine, errors))

        let! audiobooks =
            metadata
            |> List.map (mapTkkgMetadataToAudiobook source)
            |> List.sequenceResultA
            |> Result.mapError (fun errors -> String.Join(Environment.NewLine, errors)) 

        let artist = source.ContentId |> createPredefinedTkkgArtist
         
        return artist, audiobooks
    }


/// <summary>
/// Gets a list of all ids, grouped by audiobook
/// </summary>
let idCollection (client: HttpClient) (source: Inputs.Source) =
    taskResult {
        if source.ContentId <> Constants.TkkgSpotifyId then return! Error ["Can only create an id-collection for TKKG data"]
        else
            let! metadata = () |> parseTkkgPage client
            return metadata |> List.map parseTkkgIdsFromMetadata   
    }