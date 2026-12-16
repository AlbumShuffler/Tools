module DuplicateTitlesTests

open System
open System.IO
open System.Threading.Tasks
open Spectre.Console
open Xunit
open FsUnit.Xunit
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever.Retrievers
open KassettenWechsler.DataRetriever.Retrievers.DuplicateTitles

let private book (id: string) (name: string) : Outputs.Audiobook =
    { Id = id; Name = name; UrlToOpen = "https://example.com"; Images = []; Description = None }

let private source (provider: string) (contentId: string) : Inputs.Source =
    { ProviderId = provider; ContentId = contentId; Type = "artist"; IgnoreIds = []; ItemNameFilter = [] }

let private artist (name: string) : Intermediate.Artist =
    { Id = $"artist-{name}"; Name = name; Images = [] }

let private ids (items: Outputs.Audiobook list) = items |> List.map _.Id

let private dedupe items =
    let result = removeDuplicateTitles items
    result.Kept, result.Duplicates

let private run (retriever: Retrievers.Retriever) (src: Inputs.Source) =
    (retriever src).GetAwaiter().GetResult()

[<Fact>]
let ``an empty list gives an empty list and no drops`` () =
    removeDuplicateTitles [] |> should equal { Kept = []; Duplicates = []; Untitled = [] }

[<Fact>]
let ``without duplicates the input is returned unchanged`` () =
    let items = [ book "3" "C"; book "1" "A"; book "2" "B" ]
    removeDuplicateTitles items |> should equal { Kept = items; Duplicates = []; Untitled = [] }

[<Fact>]
let ``a pair keeps the smaller id at the position of the first occurrence`` () =
    let items = [ book "x" "Before"; book "9" "Folge 1"; book "y" "Between"; book "5" "Folge 1"; book "z" "After" ]
    let kept, dropped = dedupe items
    ids kept |> should equal [ "x"; "5"; "y"; "z" ]
    dropped |> should equal [ { Title = "Folge 1"; KeptId = "5"; DroppedIds = [ "9" ] } ]

[<Fact>]
let ``a triple keeps the smallest id and drops the other two in one entry`` () =
    let items = [ book "b" "T"; book "c" "T"; book "a" "T" ]
    let kept, dropped = dedupe items
    ids kept |> should equal [ "a" ]
    dropped |> should equal [ { Title = "T"; KeptId = "a"; DroppedIds = [ "b"; "c" ] } ]

[<Fact>]
let ``independent duplicate titles are resolved separately and keep first occurrence order`` () =
    let items =
        [ book "u1" "Unique 1"
          book "b2" "Second"
          book "a9" "First"
          book "u2" "Unique 2"
          book "a1" "Second"
          book "a3" "First"
          book "u3" "Unique 3" ]
    let kept, dropped = dedupe items
    ids kept |> should equal [ "u1"; "a1"; "a3"; "u2"; "u3" ]
    dropped
    |> should equal
        [ { Title = "Second"; KeptId = "a1"; DroppedIds = [ "b2" ] }
          { Title = "First"; KeptId = "a3"; DroppedIds = [ "a9" ] } ]

[<Fact>]
let ``ids are compared ordinally`` () =
    let kept, dropped = dedupe [ book "a1" "T"; book "B1" "T" ]
    ids kept |> should equal [ "B1" ]
    dropped |> should equal [ { Title = "T"; KeptId = "B1"; DroppedIds = [ "a1" ] } ]

[<Fact>]
let ``titles that differ only in case are not merged`` () =
    let items = [ book "1" "Folge 1"; book "2" "folge 1"; book "3" "FOLGE 1" ]
    dedupe items |> should equal (items, ([] : DroppedDuplicates list))

[<Fact>]
let ``titles that differ only in whitespace are not merged`` () =
    let items = [ book "1" "Folge 1"; book "2" "Folge 1 "; book "3" "Folge  1"; book "4" "Folge 1" ]
    dedupe items |> should equal (items, ([] : DroppedDuplicates list))

[<Fact>]
let ``the same id with the same title twice collapses to one item`` () =
    let kept, dropped = dedupe [ book "1" "T"; book "1" "T" ]
    kept |> should equal [ book "1" "T" ]
    dropped |> should equal [ { Title = "T"; KeptId = "1"; DroppedIds = [ "1" ] } ]

[<Fact>]
let ``null, empty and whitespace-only names are dropped and reported in input order`` () =
    let items =
        [ book "t3" "Third"
          book "n" null
          book "t1" "First"
          book "e" ""
          book "w" " \t\u00A0"
          book "t2" "Second" ]
    let result = removeDuplicateTitles items
    ids result.Kept |> should equal [ "t3"; "t1"; "t2" ]
    ids result.Untitled |> should equal [ "n"; "e"; "w" ]
    result.Duplicates |> should be Empty

[<Fact>]
let ``untitled items are not grouped as duplicates of each other`` () =
    let result = removeDuplicateTitles [ book "b" ""; book "a" ""; book "c" "T"; book "d" "T" ]
    ids result.Untitled |> should equal [ "b"; "a" ]
    result.Duplicates |> should equal [ { Title = "T"; KeptId = "c"; DroppedIds = [ "d" ] } ]
    ids result.Kept |> should equal [ "c" ]

[<Fact>]
let ``a list with only untitled items keeps nothing`` () =
    let items = [ book "1" null; book "2" ""; book "3" "   " ]
    removeDuplicateTitles items |> should equal { Kept = []; Duplicates = []; Untitled = items }

[<Fact>]
let ``describeUntitled names provider, artist, content and album id`` () =
    let text = describeUntitled (source "spotify" "content-42") (artist "Professor van Dusen") (book "album-7" "")
    for part in [ "spotify"; "Professor van Dusen"; "content-42"; "album-7" ] do
        text |> should haveSubstring part

[<Fact>]
let ``describe names provider, artist, content, title, kept id and every dropped id`` () =
    let text =
        describe (source "spotify" "content-42") (artist "Professor van Dusen")
            { Title = "Der Fall [X]"; KeptId = "kept-id"; DroppedIds = [ "drop-1"; "drop-2" ] }
    for part in [ "spotify"; "Professor van Dusen"; "content-42"; "Der Fall [X]"; "kept-id"; "drop-1"; "drop-2" ] do
        text |> should haveSubstring part

[<Fact>]
let ``the decorator returns an inner error unchanged`` () =
    let inner : Retrievers.Retriever = fun _ -> Task.FromResult(Error "x")
    run (withoutDuplicateTitles inner) (source "spotify" "c") |> should equal (Error "x" : Result<Intermediate.Artist * Outputs.Audiobook list, string>)

[<Fact>]
let ``the decorator keeps the artist and dedupes the list on Ok`` () =
    let a = artist "Oscar Wilde & Mycroft Holmes"
    let inner : Retrievers.Retriever = fun _ -> Task.FromResult(Ok (a, [ book "2" "T"; book "u" "U"; book "1" "T" ]))
    match run (withoutDuplicateTitles inner) (source "spotify" "c") with
    | Ok (artist, items) ->
        artist |> should equal a
        ids items |> should equal [ "1"; "u" ]
    | Error e -> failwith $"expected Ok, got Error {e}"

[<Fact>]
let ``the decorator dedupes each call on its own`` () =
    let inner : Retrievers.Retriever =
        fun src ->
            match src.ContentId with
            | "first" -> Task.FromResult(Ok (artist "A", [ book "a2" "Shared"; book "a1" "Shared" ]))
            | _ -> Task.FromResult(Ok (artist "B", [ book "b1" "Shared"; book "b0" "Other" ]))
    let decorated = withoutDuplicateTitles inner
    let first = run decorated (source "spotify" "first")
    let second = run decorated (source "deezer" "second")
    let items result =
        match result with
        | Ok (_, items) -> items
        | Error e -> failwith $"expected Ok, got Error {e}"
    items first |> should equal [ book "a1" "Shared" ]
    items second |> should equal [ book "b1" "Shared"; book "b0" "Other" ]

[<CollectionDefinition("AnsiConsole", DisableParallelization = true)>]
type AnsiConsoleCollection() = class end

[<Collection("AnsiConsole")>]
type LogOutputTests() =
    let captureConsole (action: unit -> unit) : string list =
        use writer = new StringWriter()
        let console =
            AnsiConsole.Create(
                AnsiConsoleSettings(
                    Ansi = AnsiSupport.No,
                    ColorSystem = ColorSystemSupport.NoColors,
                    Interactive = InteractionSupport.No,
                    Out = AnsiConsoleOutput(writer)))
        console.Profile.Width <- 10_000
        let previous = AnsiConsole.Console
        AnsiConsole.Console <- console
        try
            action ()
        finally
            AnsiConsole.Console <- previous
        writer.ToString().Split('\n')
        |> Array.map _.TrimEnd('\r')
        |> Array.filter (String.IsNullOrWhiteSpace >> not)
        |> List.ofArray

    [<Fact>]
    member _.``the decorator prints one warning per collapsed title and per untitled album with markup rendered literally`` () =
        let inner : Retrievers.Retriever =
            fun _ -> Task.FromResult(Ok (artist "Professor van Dusen", [ book "9" "Der Fall [X]"; book "u" " "; book "5" "Der Fall [X]" ]))
        let lines = captureConsole (fun () -> run (withoutDuplicateTitles inner) (source "spotify" "c-1") |> ignore)
        lines |> should haveLength 2
        lines
        |> List.filter _.StartsWith("WARNING Duplicate title")
        |> should equal [ "WARNING Duplicate title on spotify for 'Professor van Dusen' (content c-1): \"Der Fall [X]\" kept 5, dropped 9" ]
        lines
        |> List.filter _.StartsWith("WARNING Album without title")
        |> should equal [ "WARNING Album without title on spotify for 'Professor van Dusen' (content c-1): dropped u" ]
