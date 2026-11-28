namespace Spectara.Revela.Features.Generate.Filtering.Ast;

/// <summary>
/// Base class for all filter expression AST nodes.
/// </summary>
internal closed class FilterNode
{
    /// <summary>
    /// Gets the position in the source where this node starts.
    /// </summary>
    public int Position { get; init; }
}

