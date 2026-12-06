using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// What a serializer of the library says about the objects the library installs for its provider. The serializer is
// what renders the row-history DDL, and a wrapper of a shipped provider forwards it whatever id the wrapper reports,
// so the owned-name rule follows the serializer as well as the provider id (ORML-434). Internal: the two shipped
// serializers are public, so they implement it explicitly and no public member appears.
internal interface IOwnedNameSource
{
    // The rule of the provider whose serializer this is: the kind and the name of the library-owned object a node
    // changes, or null.
    Func<Node, (string Kind, string Name)?> OwnedNameRule { get; }
}
