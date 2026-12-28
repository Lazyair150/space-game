using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// 只读回放导出：仅从已开始的 Authority 会话、概念选择和已接受命令转录构造导出内容，
/// 不修改会话状态，也不导入或恢复会话。拥有者可见投影与实时状态使用同一投影器。
/// </summary>
internal static class HostReadOnlyReplayExporter
{
    public static HostReplayExportDto Export(
        AuthoritySession session,
        HostConceptSelection concepts,
        HostTranscript transcript,
        HostContentRuntime content,
        HostSessionState state)
    {
        var viewer = HostStateSnapshotter.ResolveReplayViewer(state);
            var phaseGraph = concepts.PhaseGraph;
            var protocol = concepts.Protocol;
            var phaseTrace = new List<string> { phaseGraph.InitialPhaseId };
            var beginTransition = phaseGraph.Transitions.FirstOrDefault(edge => edge.FromPhaseId == phaseGraph.InitialPhaseId && edge.Trigger == PhaseTrigger.BeginBattle);
            if (beginTransition is not null) phaseTrace.Add(beginTransition.ToPhaseId);
            var finalPhase = session.GetView(viewer).Battle.Phase;
            if (!string.Equals(phaseTrace[^1], finalPhase, StringComparison.Ordinal)) phaseTrace.Add(finalPhase);
            var lockOperations = transcript.Operations.Where(operation => operation.Op == "prep.lock").ToArray();
            var preparationTrace = new List<string>();
            if (lockOperations.Length > 0)
            {
                preparationTrace.Add(protocol.Initial.ToString());
                var preparationNode = protocol.Initial;
                foreach (var _ in lockOperations)
                {
                    var trigger = preparationNode == PreparationNode.PreparingPlayer0
                        ? PreparationTrigger.LockPlayer0
                        : PreparationTrigger.LockPlayer1;
                    if (protocol.TryNext(preparationNode, trigger, out var nextNode))
                    {
                        preparationNode = nextNode;
                        preparationTrace.Add(preparationNode.ToString());
                    }
                }
                if (protocol.TryNext(preparationNode, PreparationTrigger.Compile, out var consumedNode))
                    preparationTrace.Add(consumedNode.ToString());
            }
            var context = new HostReplayContextDto(
                HostConceptCatalog.StateOf(concepts),
                session.ExportReplayConfigurationDigest(),
                phaseTrace,
                preparationTrace,
                HostConceptCatalog.Descriptors,
                phaseGraph.Id,
                phaseGraph.Phases.Select(node => new HostReplayPhaseNodeDto(
                    node.Id,
                    node.Name,
                    Enum.GetValues<PhaseCapability>()
                        .Where(capability => capability != PhaseCapability.None && node.Capabilities.HasFlag(capability))
                        .Select(capability => capability.ToString())
                        .ToArray())).ToArray(),
                phaseGraph.Transitions.Select(edge => new HostReplayPhaseTransitionDto(
                    edge.FromPhaseId, edge.ToPhaseId, edge.Trigger.ToString())).ToArray(),
                protocol.Id,
                protocol.Nodes.Select(node => new HostReplayProtocolNodeDto(
                    node.Id.ToString(),
                    node.Capabilities.Select(capability => capability.ToString()).ToArray())).ToArray(),
                protocol.Transitions.Select(edge => new HostReplayProtocolTransitionDto(
                    edge.From.ToString(), edge.To.ToString(), edge.Trigger.ToString())).ToArray());
            return new HostReplayExportDto(
                "atb-duel.readonly-replay.v1",
                true,
                AtbDuelApi.Version,
                content.Document.ContentVersion,
                session.ExportProjectedReplay(viewer),
                context);
    }
}
