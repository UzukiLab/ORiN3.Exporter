using Azemichi.ORiN3.Exporter.Core.Configuration;
using Azemichi.ORiN3.Exporter.Core.Metrics;

namespace Azemichi.ORiN3.Exporter.Core.Mapping;

/// <summary>Labels flow down the object tree: a child adds to (and may override) its parent's labels.</summary>
public static class LabelTree
{
    public static Labels For(Labels parent, ObjectConfig obj) => parent.With(Labels.From(obj.Labels));
}
