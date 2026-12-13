namespace KassettenWechsler.DataRetriever.Ids

type CanonicalId = CanonicalId of int

module CanonicalId =
    let value = function CanonicalId s -> s
    let create = CanonicalId

