module KassettenWechsler.DataRetriever.Cli

open KassettenWechsler.Shared.Outputs


// TODO: Replace this with argu or some other library


type private CommandLineArguments = {
    SpotifyClientId: string
    SpotifyClientSecret: string
    TidalClientId: string
    TidalClientSecret: string
    InputFile: string
    MetadataFile: string
    OutputFolder: string
}

type GlobalConfiguration = {
    InputFile: string
    MetadataFile: string
    OutputFolder: string
    SpotifyConfig: Retrievers.Spotify.SpotifyConfig
    TidalConfig: Retrievers.Tidal.TidalConfig
}


/// <summary>
/// Interprets the given arguments as the seven required parameters: Spotify client id, Spotify client secret,
/// Tidal client id, Tidal client secret, input file, metadata file, output directory.
/// </summary>
/// <returns>
/// Result.Ok if there are seven parameters, Result.Error otherwise
/// </returns>
let private parseCommandLineArgs (args: string[]) : Result<CommandLineArguments, string> =
    match args with
    | [| spotifyClientId; spotifyClientSecret; tidalClientId; tidalClientSecret; inputFilePath; metadataFilePath; outputPath |] -> 
        Ok { 
            SpotifyClientId = spotifyClientId
            SpotifyClientSecret = spotifyClientSecret
            TidalClientId = tidalClientId
            TidalClientSecret = tidalClientSecret
            InputFile = inputFilePath
            MetadataFile = metadataFilePath
            OutputFolder = outputPath
        }
    | _ ->
        Error "Required arguments: <spotify-client-id> <spotify-client-secret> <tidal-client-id> <tidal-client-secret> <input-source-file-path> <input-metadata-file-path> <output-path>"


let fromCliArgument (argv: string[]) =
    argv
    |> parseCommandLineArgs
    |> Result.map (fun arguments ->
        {
            InputFile = arguments.InputFile
            MetadataFile = arguments.MetadataFile
            OutputFolder = arguments.OutputFolder
            SpotifyConfig = { ClientId = arguments.SpotifyClientId; ClientSecret = arguments.SpotifyClientSecret }
            TidalConfig = { ClientId = arguments.TidalClientId; ClientSecret = arguments.TidalClientSecret }
        })
    