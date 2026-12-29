using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace SBrain.Vault;

/// <summary>Lectura de YAML no confiable con el modelo de representación de YamlDotNet.</summary>
internal static class GuardedYaml
{
    /// <summary>Como <see cref="YamlStream.Load(TextReader)"/>, pero rechaza los alias a listas o mapas dentro de una clave.
    /// La librería calcula el hash de cada clave recorriendo los alias: unas pocas líneas bastan para que no termine.</summary>
    /// <exception cref="YamlException">El documento no es válido o una clave contiene uno de esos alias.</exception>
    /// <exception cref="InvalidOperationException">El documento no es válido o tiene demasiados niveles.</exception>
    internal static YamlStream Load(TextReader reader)
    {
        var stream = new YamlStream();
        stream.Load(new KeyAliasGuard(new Parser(reader)));
        return stream;
    }

    private sealed class KeyAliasGuard(IParser inner) : IParser
    {
        // Colecciones abiertas: si son mapas, si toca una clave y si están dentro de una clave.
        private readonly Stack<(bool Mapping, bool KeyNext, bool InKey)> _open = new();
        private readonly HashSet<AnchorName> _scalars = [];

        public ParsingEvent? Current => inner.Current;

        public bool MoveNext()
        {
            if (!inner.MoveNext())
            {
                return false;
            }
            switch (inner.Current)
            {
                case DocumentStart:
                    _scalars.Clear();
                    break;
                case MappingStart or SequenceStart:
                    var start = (NodeEvent)inner.Current;
                    _scalars.Remove(start.Anchor);
                    _open.Push((start is MappingStart, start is MappingStart, StartNode()));
                    break;
                case MappingEnd or SequenceEnd:
                    _open.Pop();
                    break;
                case Scalar scalar:
                    StartNode();
                    if (!scalar.Anchor.IsEmpty)
                    {
                        _scalars.Add(scalar.Anchor);
                    }
                    break;
                // Un ancla aún sin definir puede acabar siendo una colección, incluso la que contiene el alias.
                case AnchorAlias alias when StartNode() && !_scalars.Contains(alias.Value):
                    throw new YamlException(alias.Start, alias.End, "Una clave no puede contener alias a listas ni mapas.");
            }
            return true;
        }

        /// <summary>Anota un nodo en la colección abierta. Indica si es una clave o está dentro de una.</summary>
        private bool StartNode()
        {
            if (!_open.TryPop(out var parent))
            {
                return false;
            }
            _open.Push(parent with { KeyNext = parent.Mapping && !parent.KeyNext });
            return parent.InKey || parent.KeyNext;
        }
    }
}
