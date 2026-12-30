using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.OrmLite.Generator;

internal sealed class InitPlan
{
    private readonly List<CsStatement> _statements = new();
    private readonly List<CsMethod> _methods = new();

    internal IReadOnlyList<CsStatement> Statements => _statements;

    internal IReadOnlyList<CsMethod> Methods => _methods;

    internal void Run(CsStatement statement) => _statements.Add(statement);

    internal void Add(CsMethod method) => _methods.Add(method);

    internal void Define(string name, IEnumerable<CsStatement> body) => Add(new CsMethod(Cs.Void, name)
    {
        Modifiers = new Values<string>(new[] { "private", "static" }),
        Body = new CsBody(body.ToArray()),
    });

    internal void Phase(string name, IEnumerable<CsStatement> body)
    {
        Define(name, body);
        Run(Cs.Statement(Cs.Id(name).Call()));
    }

    internal void Split(int size, Func<int, string> name)
    {
        if (_statements.Count <= size) return;
        var groups = _statements.Chunk(size).ToArray();
        _statements.Clear();
        for (var i = 0; i < groups.Length; i++) Phase(name(i), groups[i]);
    }
}
