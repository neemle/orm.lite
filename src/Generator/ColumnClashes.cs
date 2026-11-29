using System;
using System.Collections.Generic;
using System.Linq;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// The one check for column names that two mapped properties of an entity share. Names are compared as the databases
/// compare them, ignoring case. Each reader reports what it finds under its own id: an embedded leaf among them is
/// ORMLITE051, an external mapping ORMLITE053, and a single-table family judges its whole name space as ORMLITE052.
/// </summary>
internal static class ColumnClashes
{
    /// <summary>Every shared column name with the properties that share it, in the order they were read.</summary>
    internal static IEnumerable<IGrouping<string, Prop>> DuplicateColumns(IEnumerable<Prop> props) =>
        props.GroupBy(p => p.Column, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1);
}
