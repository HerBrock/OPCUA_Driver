using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Client;

namespace OpcUaDriver.Internal;

/// <summary>
/// Walks the server's node tree level by level (breadth first) and returns it as <see cref="BrowseNode"/>.
/// Only Objects and Variables are followed; that is where the data lives.
/// </summary>
internal sealed class NodeBrowser(ISession session, ILogger logger)
{
    /// <summary>Safety limit: a huge server could otherwise return hundreds of thousands of nodes.</summary>
    public const int MaxNodes = 10_000;

    public async Task<BrowseNode> BrowseAsync(NodeId start, int maxDepth, CancellationToken ct)
    {
        var root = await ReadRootAsync(start, ct);
        var visited = new HashSet<NodeId> { start };
        var level = new List<TreeNode> { root };
        var total = 1;

        // One round trip per level: browse every node of the current level at once.
        for (var depth = 0; depth < maxDepth && level.Count > 0; depth++)
        {
            var references = await BrowseChildrenAsync(level, ct);
            var next = new List<TreeNode>();

            for (var i = 0; i < level.Count; i++)
            {
                foreach (var reference in references[i])
                {
                    var nodeId = ExpandedNodeId.ToNodeId(reference.NodeId, session.NamespaceUris);
                    if (nodeId is null || !visited.Add(nodeId))
                        continue; // node on another server, or already seen (trees can have loops)

                    if (total >= MaxNodes)
                    {
                        logger.LogWarning("Browse stopped at {Max} nodes. Use a deeper startNodeId or a smaller maxDepth.", MaxNodes);
                        return root.ToBrowseNode();
                    }

                    var child = new TreeNode(nodeId, reference.BrowseName.ToString(),
                        reference.DisplayName?.Text ?? reference.BrowseName.Name, reference.NodeClass);
                    level[i].Children.Add(child);
                    next.Add(child);
                    total++;
                }
            }

            await ReadDataTypesAsync(next.Where(n => n.NodeClass == NodeClass.Variable).ToList(), ct);
            level = next;
        }

        return root.ToBrowseNode();
    }

    private async Task<TreeNode> ReadRootAsync(NodeId start, CancellationToken ct)
    {
        var request = new ReadValueIdCollection
        {
            new ReadValueId { NodeId = start, AttributeId = Attributes.NodeClass },
            new ReadValueId { NodeId = start, AttributeId = Attributes.BrowseName },
            new ReadValueId { NodeId = start, AttributeId = Attributes.DisplayName },
            new ReadValueId { NodeId = start, AttributeId = Attributes.DataType }
        };
        var response = await session.ReadAsync(null, 0, TimestampsToReturn.Neither, request, ct);
        var r = response.Results;

        if (StatusCode.IsBad(r[0].StatusCode))
            throw new ArgumentException($"Start node '{start}' does not exist on the server ({OpcUaMapping.ToStatusName(r[0].StatusCode)}).");

        var nodeClass = (NodeClass)Convert.ToInt32(r[0].Value);
        var browseName = (r[1].Value as QualifiedName)?.ToString() ?? start.ToString();
        var displayName = (r[2].Value as LocalizedText)?.Text ?? browseName;

        return new TreeNode(start, browseName, displayName, nodeClass)
        {
            DataType = StatusCode.IsGood(r[3].StatusCode) ? DataTypeName(r[3].Value as NodeId) : null
        };
    }

    /// <summary>Returns, for each parent, the list of its child references.</summary>
    private async Task<List<List<ReferenceDescription>>> BrowseChildrenAsync(List<TreeNode> parents, CancellationToken ct)
    {
        var result = parents.Select(_ => new List<ReferenceDescription>()).ToList();
        var maxPerBrowse = session.OperationLimits?.MaxNodesPerBrowse ?? 0;
        var indexed = parents.Select((p, i) => (Index: i, Node: p)).ToList();

        foreach (var chunk in OpcUaMapping.Chunk(indexed, maxPerBrowse))
        {
            var request = new BrowseDescriptionCollection(chunk.Select(p => new BrowseDescription
            {
                NodeId = p.Node.NodeId,
                BrowseDirection = BrowseDirection.Forward,
                ReferenceTypeId = ReferenceTypeIds.HierarchicalReferences,
                IncludeSubtypes = true,
                NodeClassMask = (uint)(NodeClass.Object | NodeClass.Variable),
                ResultMask = (uint)BrowseResultMask.All
            }));

            var response = await session.BrowseAsync(null, null, 0, request, ct);

            for (var j = 0; j < chunk.Count; j++)
            {
                var browseResult = response.Results[j];
                result[chunk[j].Index].AddRange(browseResult.References);

                // A server may return the references in pages. The continuation point asks for the next page.
                var continuationPoint = browseResult.ContinuationPoint;
                while (continuationPoint is { Length: > 0 })
                {
                    var next = await session.BrowseNextAsync(null, false, [continuationPoint], ct);
                    var page = next.Results[0];
                    result[chunk[j].Index].AddRange(page.References);
                    continuationPoint = page.ContinuationPoint;
                }
            }
        }

        return result;
    }

    private async Task ReadDataTypesAsync(List<TreeNode> variables, CancellationToken ct)
    {
        var maxPerRead = session.OperationLimits?.MaxNodesPerRead ?? 0;
        foreach (var chunk in OpcUaMapping.Chunk(variables, maxPerRead))
        {
            var request = new ReadValueIdCollection(chunk.Select(v => new ReadValueId { NodeId = v.NodeId, AttributeId = Attributes.DataType }));
            var response = await session.ReadAsync(null, 0, TimestampsToReturn.Neither, request, ct);
            for (var i = 0; i < chunk.Count; i++)
            {
                if (StatusCode.IsGood(response.Results[i].StatusCode))
                    chunk[i].DataType = DataTypeName(response.Results[i].Value as NodeId);
            }
        }
    }

    /// <summary>"i=11" becomes "Double". Types that are not built in keep their NodeId.</summary>
    private static string? DataTypeName(NodeId? dataType)
    {
        if (dataType is null)
            return null;
        var builtIn = TypeInfo.GetBuiltInType(dataType);
        return builtIn != BuiltInType.Null ? builtIn.ToString() : dataType.ToString();
    }

    /// <summary>Mutable node used while building the tree; converted to the public record at the end.</summary>
    private sealed class TreeNode(NodeId nodeId, string browseName, string displayName, NodeClass nodeClass)
    {
        public NodeId NodeId { get; } = nodeId;
        public NodeClass NodeClass { get; } = nodeClass;
        public string? DataType { get; set; }
        public List<TreeNode> Children { get; } = [];

        public BrowseNode ToBrowseNode() => new(
            NodeId.ToString(), browseName, displayName, NodeClass.ToString(), DataType,
            Children.Select(c => c.ToBrowseNode()).ToList());
    }
}
