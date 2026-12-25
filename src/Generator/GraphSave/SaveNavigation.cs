using Neemle.CSharpComposer.Model;

namespace Neemle.OrmLite.Generator.GraphSave;

internal sealed record SaveNavigation(string Name, string Target, CsExpression Binding);
