namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>One jar whose type is rewritten before it is handed to its next holder.</summary>
internal sealed record ResourceTransferJarChange(JarId JarId, JarType Type);

/// <summary>The source-world half of a validated, deterministic resource-transfer plan.</summary>
internal sealed record ResourceTransferSourceScript(
    IReadOnlyList<ResourceTransferJarChange> Changes,
    IReadOnlyList<JarId> ResourceToMain,
    IReadOnlyList<JarId> MainLeaves,
    LiquidMark MovedLiquidType,
    int MovedLiquidCount,
    int FinalStoredLiquidCount,
    int FilledJars,
    int ReshapedJars);

/// <summary>A jar crossing from the source world into the target world.</summary>
internal sealed record ResourceTransferIncomingJar(JarId Id, JarType Type);

/// <summary>The target-world half of a validated, deterministic resource-transfer plan.</summary>
internal sealed record ResourceTransferTargetScript(
    IReadOnlyList<JarId> MainToResource,
    IReadOnlyList<ResourceTransferIncomingJar> IncomingToMain,
    IReadOnlyList<ResourceTransferIncomingJar> IncomingToResource);

internal sealed partial class World
{
    /// <summary>Applies the source world's half as one real Core transition (ADR-0029).</summary>
    internal WorldCommandResult ApplyResourceTransferSource(ResourceTransferSourceScript script)
    {
        ArgumentNullException.ThrowIfNull(script);
        return RunTransition(TransitionKind.ResourceTransfer, null, scope =>
        {
            scope.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.ResourceTransfer).ToIntent());
            if (Main.Workbench is not { } mainWorkbench)
            {
                throw new InvalidOperationException("资源转移的源世界没有主工作台。");
            }

            ValidateSourceScript(script, mainWorkbench);

            // Type rewrites happen before movement so an incoming X jar already has the
            // liquid/shape it earned on X's workbench when it is appended to X.Main.
            foreach (var change in script.Changes)
            {
                var jar = FindJarIn(change.JarId)
                    ?? throw new InvalidOperationException($"资源转移改动引用了不存在的 jar：{change.JarId}。");
                jar.Type = change.Type;
            }

            foreach (var id in script.ResourceToMain)
            {
                if (!Resource.TryGetJar(id, out var jar)
                    || !Resource.TryTransferJarTo(Main, jar, executionId: null, scope))
                {
                    throw new InvalidOperationException($"资源区→主工作台的 jar 转移失败：{id}。");
                }
            }

            foreach (var id in script.MainLeaves)
            {
                if (!Main.TryGetJar(id, out var jar) || !Main.RemoveJar(jar, executionId: null, scope))
                {
                    throw new InvalidOperationException($"主工作台交出 jar 失败：{id}。");
                }
            }

            if (script.MovedLiquidCount > 0)
            {
                var check = Resource.CheckRemoveLiquidOfType(script.MovedLiquidType, script.MovedLiquidCount);
                if (!check.Accepted)
                {
                    throw new InvalidOperationException(check.Reason ?? "资源区散装液转移失败。");
                }

                var removed = Resource.RemoveLiquidOfType(
                    script.MovedLiquidType, script.MovedLiquidCount, scope);
                if (removed != script.MovedLiquidCount)
                {
                    throw new InvalidOperationException("资源区散装液在提交前不足。");
                }
            }

            mainWorkbench.ApplyResourceTransferStoredLiquidCount(script.FinalStoredLiquidCount);
            scope.MarkChanged(Resource);
            scope.MarkChanged(Main);
            scope.AddFact(new ResourceTransferAppliedFact(
                script.ResourceToMain.Count + script.MainLeaves.Count,
                script.Changes.Count,
                -script.MovedLiquidCount));
            return WorldCommandResult.Success();
        }, logicalActionId: "resource-transfer");
    }

    /// <summary>Applies the target world's half as one real Core transition (ADR-0029).</summary>
    internal WorldCommandResult ApplyResourceTransferTarget(ResourceTransferTargetScript script)
    {
        ArgumentNullException.ThrowIfNull(script);
        return RunTransition(TransitionKind.ResourceTransfer, null, scope =>
        {
            scope.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.ResourceTransfer).ToIntent());
            if (Main.Workbench is null)
            {
                throw new InvalidOperationException("资源转移的目标世界没有主工作台。");
            }

            ValidateTargetScript(script);

            // Existing Y.Main jars are older than incoming X jars and therefore leave first.
            foreach (var id in script.MainToResource)
            {
                if (!Main.TryGetJar(id, out var jar)
                    || !Main.TryTransferJarTo(Resource, jar, executionId: null, scope))
                {
                    throw new InvalidOperationException($"目标主工作台→资源区的 jar 转移失败：{id}。");
                }
            }

            foreach (var incoming in script.IncomingToResource)
            {
                Resource.AddJar(new Jar(incoming.Type, incoming.Id), scope);
            }

            foreach (var incoming in script.IncomingToMain)
            {
                Main.AddJar(new Jar(incoming.Type, incoming.Id), scope);
            }

            scope.MarkChanged(Resource);
            scope.MarkChanged(Main);
            scope.AddFact(new ResourceTransferAppliedFact(
                script.MainToResource.Count + script.IncomingToMain.Count + script.IncomingToResource.Count,
                0,
                0));
            return WorldCommandResult.Success();
        }, logicalActionId: "resource-transfer");
    }

    private void ValidateSourceScript(ResourceTransferSourceScript script, Workbench mainWorkbench)
    {
        var resourceIds = Resource.Jars.Select(jar => jar.Id).ToHashSet();
        var mainIds = Main.Jars.Select(jar => jar.Id).ToHashSet();
        var toMain = new HashSet<JarId>();
        foreach (var id in script.ResourceToMain)
        {
            if (!toMain.Add(id) || !resourceIds.Contains(id))
            {
                throw new InvalidOperationException($"资源区→主工作台脚本引用无效或重复的 jar：{id}。");
            }
        }

        var leaves = new HashSet<JarId>();
        foreach (var id in script.MainLeaves)
        {
            if (!leaves.Add(id) || !(mainIds.Contains(id) || toMain.Contains(id)))
            {
                throw new InvalidOperationException($"主工作台交出脚本引用无效或重复的 jar：{id}。");
            }
        }

        if (mainIds.Count + toMain.Count > mainWorkbench.JarCapacity)
        {
            throw new InvalidOperationException("资源转移脚本超过 X 主工作台 jar 容量。");
        }

        var changed = new HashSet<JarId>();
        foreach (var change in script.Changes)
        {
            if (!changed.Add(change.JarId) || !(resourceIds.Contains(change.JarId) || mainIds.Contains(change.JarId) || toMain.Contains(change.JarId)))
            {
                throw new InvalidOperationException($"资源转移形状脚本引用了无效或重复的 jar：{change.JarId}。");
            }
        }

        if (script.MovedLiquidCount < 0 || (script.MovedLiquidCount > 0 && script.MovedLiquidType == LiquidMark.Empty))
        {
            throw new InvalidOperationException("资源转移散装液数量无效。");
        }

        if (script.FinalStoredLiquidCount < 0 || script.FinalStoredLiquidCount > mainWorkbench.LiquidCapacity)
        {
            throw new InvalidOperationException("资源转移存量液数量越界。");
        }
    }

    private void ValidateTargetScript(ResourceTransferTargetScript script)
    {
        var mainIds = Main.Jars.Select(jar => jar.Id).ToHashSet();
        var originalResourceIds = Resource.Jars.Select(jar => jar.Id).ToHashSet();
        var moves = new HashSet<JarId>();
        foreach (var id in script.MainToResource)
        {
            if (!moves.Add(id) || !mainIds.Contains(id))
            {
                throw new InvalidOperationException($"目标主工作台→资源区脚本引用无效或重复的 jar：{id}。");
            }
        }

        var incoming = new HashSet<JarId>();
        foreach (var jar in script.IncomingToMain.Concat(script.IncomingToResource))
        {
            if (!incoming.Add(jar.Id) || originalResourceIds.Contains(jar.Id) || mainIds.Contains(jar.Id) || TryGetJar(jar.Id, out _))
            {
                throw new InvalidOperationException($"目标世界已经持有或将重复接收 jar：{jar.Id}。");
            }
        }

        if (mainIds.Count - moves.Count + script.IncomingToMain.Count > Main.Workbench!.JarCapacity)
        {
            throw new InvalidOperationException("资源转移脚本超过 Y 主工作台 jar 容量。");
        }

        if (Resource.Jars.Count + moves.Count + script.IncomingToResource.Count > Resource.JarCapacity)
        {
            throw new InvalidOperationException("资源转移脚本超过 Y 资源区 jar 容量。");
        }
    }

    private Jar? FindJarIn(JarId id)
    {
        if (Main.TryGetJar(id, out var main)) return main;
        if (Resource.TryGetJar(id, out var resource)) return resource;
        return null;
    }
}
