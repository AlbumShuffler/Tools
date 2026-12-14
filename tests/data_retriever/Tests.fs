module Tests

open System
open System.Threading.Tasks
open Xunit
open FsUnit.Xunit
open KassettenWechsler.DataRetriever.Ids

[<Fact>]
let ``initRequiredCanonicalIdSources`` () =
    let artistShortNames = [ "ddf"; "ddfk"; "tkkg"; "pw" ]
    let artistToSourceMap =
        [|
            "ddf", "dmd"
            "ddfk", "dmd"
            "tkkg", "tkkg_website"
        |] |> Map.ofArray
    let canonicalIdSourceGenerators =
        [|
            "dmd", Task.FromResult(Ok (fun _ -> Some (1 |> CanonicalId.create)))
            "tkkg_website", Task.FromResult(Ok (fun _ -> Some (2 |> CanonicalId.create)))
        |] |> Map.ofArray
        
    let result =
        (Program.validateAndInitCanonicalIdSources
            artistShortNames
            artistToSourceMap
            canonicalIdSourceGenerators)
            .GetAwaiter().GetResult()
    
    match result with
    | Ok mappers ->
        mappers.Count |> should equal 3
        mappers["ddf"]("does not matter") |> should equal (Some (CanonicalId 1))
        mappers["ddfk"]("does not matter") |> should equal (Some (CanonicalId 1))
        mappers["tkkg"]("does not matter") |> should equal (Some (CanonicalId 2))
    | Error e ->
        failwith (String.Join(" || ", e))
