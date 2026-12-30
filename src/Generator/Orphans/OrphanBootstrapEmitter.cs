using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator.Orphans;

internal sealed class OrphanBootstrapEmitter(InitPlan plan)
{
    private readonly InitPlan _plan = plan;
    private readonly HashSet<string> _used = new(BuiltNames.Of([.. plan.Statements, .. plan.Methods]));
    private readonly Dictionary<string, string> _factories = new();
    private readonly List<CsStatement> _calls = new();

    internal void Emit(ImmutableArray<Entity> entities, HashSet<(string Entity, string Nav)> blocked)
    {
        foreach (var entity in entities)
        {
            var factory = Reserve("BindOrphan" + _factories.Count);
            _factories.Add(entity.Full, factory);
            _plan.Add(OrphanBindingSource.Factory(entity, factory));
        }
        AddPhases(_factories.Values.Select(OrphanBindingSource.EntityRegistration), "RegisterOrphanEntities");
        AddPhases(OrphanCollectionReader.All(entities, blocked).Select(c =>
            OrphanBindingSource.Collection(c, _factories[c.Parent.Full], _factories[c.Child.Full])),
            "RegisterOrphanCollections");
        Initialize();
    }

    private void Initialize()
    {
        if (_calls.Count == 0) return;
        foreach (var call in _calls) _plan.Run(call);
        _plan.Split(20, index => Reserve("InitOrphanPhase" + index));
    }

    private void AddPhases(IEnumerable<CsStatement> statements, string prefix)
    {
        foreach (var group in statements.Chunk(20))
        {
            var name = Reserve(prefix + _calls.Count);
            _plan.Define(name, group);
            _calls.Add(Cs.Statement(Cs.Id(name).Call()));
        }
    }

    private string Reserve(string name)
    {
        while (!_used.Add(name)) name += "_";
        return name;
    }
}
