module AudiobookFilterTests

open Xunit
open FsUnit.Xunit
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever.Retrievers

let private book (id: string) (name: string) : Outputs.Audiobook =
    { Id = id; Name = name; UrlToOpen = "https://example.com"; Images = []; Description = None }

let private books =
    [ book "1" "TKKG Folge 1"
      book "2" "TKKG Folge 2"
      book "3" "tkkg folge 3" ]

let private source (ids: string list) (names: string list) : Inputs.Source =
    { ProviderId = "amazon"; ContentId = "x"; Type = "album"; IgnoreIds = ids; ItemNameFilter = names }

[<Fact>]
let ``an exact id match is removed`` () =
    AudiobookFilter.filterItems [ "2" ] [] books |> List.map _.Id |> should equal [ "1"; "3" ]

[<Fact>]
let ``an id is not removed by a partial match`` () =
    AudiobookFilter.filterItems [ "" ] [] books |> List.length |> should equal 3

[<Fact>]
let ``a name filter is a case sensitive substring match`` () =
    AudiobookFilter.filterItems [] [ "Folge" ] books |> List.map _.Id |> should equal [ "3" ]

[<Fact>]
let ``empty filter lists leave the items unchanged`` () =
    AudiobookFilter.filterItems [] [] books |> should equal books

[<Fact>]
let ``applySourceFilters equals filterItems on the source lists`` () =
    let src = source [ "1" ] [ "Folge 2" ]
    AudiobookFilter.applySourceFilters src books
    |> should equal (AudiobookFilter.filterItems src.IgnoreIds src.ItemNameFilter books)
