namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// A logical node: an expression of a layer above the model (a dynamic property of the entity layer), which that
    /// layer lowers into nodes of the model before the statement is rendered; the generator never renders it
    /// (DESIGN.md §7). The node names its pass, so the model and the generator know nothing of the layer.
    /// </summary>
    internal abstract class SqlLoweredExpr : SqlExpr
    {
        /// <summary>The pass that lowers the nodes of this kind.</summary>
        internal abstract ISqlLowering Lowering { get; }

        /// <summary>What the node is, for the error when it reaches the generator.</summary>
        internal abstract string Description { get; }

        internal sealed override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
    }

    /// <summary>
    /// The pass of a layer above the model that replaces its logical nodes (<see cref="SqlLoweredExpr"/>) by nodes of the
    /// model. It never changes its input.
    /// </summary>
    internal interface ISqlLowering
    {
        /// <summary>The statement without the logical nodes; a nested statement is left as it is.</summary>
        SqlStatement Lower(SqlStatement statement);

        /// <summary>A condition read on its own, outside its statement (its text, for diagnostics), without them.</summary>
        SqlExpr LowerCondition(SqlExpr condition);
    }
}
