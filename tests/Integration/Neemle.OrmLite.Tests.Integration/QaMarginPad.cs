using System.Runtime.CompilerServices;
using Neemle.OrmLite.Tests.Integration.Mapping;

namespace Neemle.OrmLite.Tests.Integration;

// QA probe for ORML-297 (QA branch only): K extra fixtures are loaded at module initialisation, to measure how many more
// loads the integration tier tolerates before GeneratedKeySchemaDiffTests hits the recipe size limit.
internal static class QaMarginPad
{
    private const int K = 2;

    [ModuleInitializer]
    internal static void Pad()
    {
        for (var i = 0; i < K; i++)
            MappingGenerator.Run("[Table(\"qa_pad_" + i + "\")] public sealed class QaPad" + i + " { public Guid Id { get; set; } }").Load();
    }
}
