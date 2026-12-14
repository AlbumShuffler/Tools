namespace KassettenWechsler.DataRetriever.Metadata

open System.Text.Json

/// <summary>
/// Type for an actual canonical id matcher. It describes the operation of taking a string and converting
/// it into a canonical id. Is an option because real-world matchers can have missing lookups
/// </summary>
/// <remarks>
/// This abstraction forgoes the fact that there is the possibility that different input sources my
/// share the same id while pointing at different content. However, since the real world possibility is
/// basically zero we ignore this for now. A "correct" implementation would need to take the shortname of the
/// content into account.
/// </remarks>
type CanonicalIdMatcher = string -> KassettenWechsler.DataRetriever.Ids.CanonicalId option

/// <summary>
/// Describes a collection of <see cref="CanonicalIdMatcher"/>s. The key of this map is the short name of the artist
/// </summary>
type CanonicalIdSources = Map<string, CanonicalIdMatcher>

module CanonicalIdSource =
    let private deserializeFromCompleteConfig (config: string) =
        use doc = config |> JsonDocument.Parse
        doc
            .RootElement
            .GetProperty("canonicalIdSource")
            .Deserialize<Map<string, string>>(KassettenWechsler.Shared.Json.serializerOptions)


    /// <summary>
    /// Reads the config file and tries to create a canonical id source.
    /// </summary>
    /// <param name="canonicalIdSourceMatchers">Map of functions that take an id in string form (provider-specific) and turn it into a canonical id; Key of the map </param>
    /// <param name="configFile">Path of the config file to read</param>
    let fromConfig (canonicalIdSourceMatchers: Map<string, CanonicalIdMatcher>) (configFile: string) : Result<CanonicalIdSources, string> =
    (*
        This is what a metadata config might have defined for the canonical id source:
            "canonicalIdSource": {
                    "ddf": "dmd",
                    "tkkg": "tkkg_website"
            }
        The short names are not matched, they are just passed through. The "dmd" or "tkkg_website" strings are replaced with
        the actual functions. The functions are defined in their respective modules
    *)
        if not <| System.IO.File.Exists(configFile) then Error $"The given config file: '%s{configFile}' does not exist"
        else
            try
                let content = System.IO.File.ReadAllText(configFile)
                // This map contains the short names of the artists as keys and the identifier of the module that handles the translation
                // from the provider-specific string-based ids into properly typed canonical ids
                let result = content |> deserializeFromCompleteConfig
                
                result
                |> Map.map (fun _ source -> canonicalIdSourceMatchers |> Map.find source)
                |> Ok
            with
            | exn -> Error $"Could not read/deserialize config file because: %s{exn.Message}"
