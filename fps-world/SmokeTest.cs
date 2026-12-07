using JarSystem.V3.Contracts;

namespace FpsWorld;

internal static class SmokeTest
{
    public static void Run()
    {
        var session = new GameSession();
        if (session.State().IsLaunched) throw new InvalidOperationException("新会话必须先进入战前构筑，不得自动启动战斗。");
        var initial = session.Launch(new LoadoutRequest("ranger-01", "starter-main", "starter-secondary", new[] { "pulse" }));
        if (ElementJarMapping.ShapeFor(ElementKind.Fire) != "圆" ||
            ElementJarMapping.ShapeFor(ElementKind.Lightning) != "方" ||
            ElementJarMapping.ShapeFor(ElementKind.Ice) != "长" ||
            ElementJarMapping.DisplayNameFor("方") != "电")
            throw new InvalidOperationException("火/电/冰必须通过契约层形状字符串映射，不能依赖 Jar 的固定 InnateElement 标签。");

        var pulseDefinition = SkillCatalog.StartingSkills.Single(skill => skill.Id == "pulse");
        var beamDefinition = SkillCatalog.StartingSkills.Single(skill => skill.Id == "beam");
        if (SkillCatalog.StartingSkills.Count != 5 ||
            SkillCatalog.StartingSkills.Select(skill => skill.Id).Distinct(StringComparer.Ordinal).Count() != 5 ||
            pulseDefinition.Profile.Tier != SkillTier.Low ||
            pulseDefinition.Profile.Polarity != SkillPolarity.Neutral ||
            pulseDefinition.Profile.Shape != "方" ||
            pulseDefinition.DemandLines.Count != 1 ||
            pulseDefinition.ToOrderRequest().Counts.Values.Sum() != 1 ||
            beamDefinition.Profile.Tier != SkillTier.Low ||
            beamDefinition.Profile.Polarity != SkillPolarity.Neutral ||
            beamDefinition.Profile.Shape != "长" ||
            beamDefinition.OrderType != V3OrderType.B)
            throw new InvalidOperationException("初始技能必须通过有序需求行生成 V3 订单，并保留 Pulse / Beam 的低级中性需求语义。");

        // 中/高级订单：等级、极性、主形与总件数都必须由需求行算出，而不是写死在卡片上。
        var chainDefinition = SkillCatalog.StartingSkills.Single(skill => skill.Id == "skill.chain-lightning");
        var frostDefinition = SkillCatalog.StartingSkills.Single(skill => skill.Id == "skill.frost-field");
        var barrageDefinition = SkillCatalog.StartingSkills.Single(skill => skill.Id == "skill.star-barrage");
        if (chainDefinition.Profile.Tier != SkillTier.Mid || chainDefinition.Profile.Polarity != SkillPolarity.Positive ||
            chainDefinition.Profile.Total != 6 || chainDefinition.EffectKind != SkillEffectKind.Chain ||
            frostDefinition.Profile.Tier != SkillTier.Mid || frostDefinition.Profile.Polarity != SkillPolarity.Negative ||
            frostDefinition.Profile.Total != 4 || frostDefinition.EffectKind != SkillEffectKind.Frost ||
            barrageDefinition.Profile.Tier != SkillTier.High || barrageDefinition.Profile.Polarity != SkillPolarity.Neutral ||
            barrageDefinition.Profile.Total != 8 || barrageDefinition.EffectKind != SkillEffectKind.Fan ||
            barrageDefinition.FanCount < 2)
            throw new InvalidOperationException("中/高级技能订单必须按需求行派生 1–9 Jar 阶级与极性，并声明各自的命中几何。");
        if (chainDefinition.DemandLines.Any(line => line.Liquid != V3Liquid.Empty) == false ||
            frostDefinition.DemandLines.Any(line => line.Liquid == V3Liquid.Yin) == false)
            throw new InvalidOperationException("阳性/阴性订单的需求行必须显式写出需要充液的 Jar，不能在界面上只显示形状。");

        if (SkillBlueprintCatalog.Blueprints.Count != 9 ||
            SkillBlueprintCatalog.Blueprints.Select(item => item.SkillId).Distinct(StringComparer.Ordinal).Count() != 9 ||
            SkillBlueprintCatalog.Blueprints.Select(item => item.TemplateId).Distinct(StringComparer.Ordinal).Count() != 9 ||
            SkillBlueprintCatalog.Blueprints.Any(item => item.DemandLines.Count == 0) ||
            SkillBlueprintCatalog.Blueprints.Count(item => item.EffectImplemented) != 3 ||
            SkillBlueprintCatalog.Blueprints.Any(item =>
            {
                try { _ = SkillCatalog.Classify(item.DemandLines); return false; }
                catch (ArgumentException) { return true; }
            }))
            throw new InvalidOperationException("九种技能蓝图必须各有唯一身份与可分类的需求行；只有已实现效果的蓝图可以标记为可玩。");
        // 蓝图转为可玩的条件：SkillCatalog 里有同身份、同需求行的实现；只改状态不写需求属于伪装。
        foreach (var blueprint in SkillBlueprintCatalog.Blueprints.Where(item => item.EffectImplemented))
        {
            var implemented = SkillCatalog.StartingSkills.SingleOrDefault(skill => skill.Id == blueprint.SkillId);
            if (implemented is null || implemented.DemandLines.Count != blueprint.DemandLines.Count ||
                !implemented.DemandLines.Zip(blueprint.DemandLines).All(pair =>
                    pair.First.Shape == pair.Second.Shape && pair.First.Liquid == pair.Second.Liquid && pair.First.Count == pair.Second.Count))
                throw new InvalidOperationException($"蓝图「{blueprint.Name}」标记为已实现，但内容库中没有同身份同需求行的技能定义。");
        }

        var catalogDefinitions = WorkbenchCatalog.Presets.Select(preset => preset.ToDefinition()).ToArray();
        if (WorkbenchCatalog.Presets.Select(preset => preset.Id).Distinct(StringComparer.Ordinal).Count() != WorkbenchCatalog.Presets.Count ||
            WorkbenchCatalog.Presets.Count < 5 ||
            catalogDefinitions.Any(definition => definition.JarCapacity <= 0 || definition.MainShapes.Count == 0) ||
            !WorkbenchCatalog.Require("starter-main").MainShapes.SequenceEqual(new[] { "圆", "方" }))
            throw new InvalidOperationException("功法库配置必须有唯一 ID，并给出可装配的 Workbench 定义。");

        if (!initial.IsLaunched || initial.SkillSlotAssignments is null || !initial.SkillSlotAssignments.SequenceEqual(new[] { "pulse" }) ||
            string.IsNullOrWhiteSpace(initial.LoadoutFingerprint))
            throw new InvalidOperationException("出战确认必须冻结包含角色、功法和技能快捷栏的 Loadout Snapshot。");

        if (initial.Workbenches.Count != WorkbenchCatalog.Presets.Count ||
            initial.Workbenches.Count(item => item.SlotId is null) != WorkbenchCatalog.Presets.Count - 2 ||
            initial.Workbenches.Select(item => item.CatalogId).Distinct(StringComparer.Ordinal).Count() != WorkbenchCatalog.Presets.Count)
            throw new InvalidOperationException("角色功法库必须展示全部已拥有实例，且 CatalogId 唯一、装配槽位只占用两项。");

        var invalidLoadoutRejected = false;
        try
        {
            _ = new GameSession().Launch(new LoadoutRequest("ranger-01", "yin-main", "starter-secondary", new[] { "pulse" }));
        }
        catch (ArgumentException)
        {
            invalidLoadoutRejected = true;
        }
        if (!invalidLoadoutRejected)
            throw new InvalidOperationException("角色液体槽与 Main 功法液性不兼容时，必须在出战前拒绝构筑。");

        var frostSession = new GameSession();
        var frostLoadout = frostSession.Launch(new LoadoutRequest(
            "frost-03", "yin-wide-main", "yin-secondary", new[] { "pulse" }));
        if (frostLoadout.CharacterId != "frost-03" ||
            frostLoadout.InnateAttributes[0] != "Yin" ||
            frostLoadout.Workbenches.Single(item => item.SlotId == "main").CatalogId != "yin-wide-main")
            throw new InvalidOperationException("寒境角色必须以冰/长形 Jar 与阴液单槽初始化，并使用能处理长形 Jar 的阴性 Main 功法。");
        for (var i = 0; i < 60; i++) frostSession.Tick();
        var frostResources = frostSession.State();
        if (frostResources.ResourceJars.Count == 0 || frostResources.ResourceJars[0].Element != "冰" ||
            !frostSession.TransferJarToWorkbench(frostResources.ResourceJars[0].JarId, "main", frostResources.ResourceJars[0].Type).Accepted ||
            !frostSession.TransferLiquidToWorkbench("main", "Yin").Accepted ||
            !frostSession.State().Skills.Single(skill => skill.Id == "pulse").Feasible)
            throw new InvalidOperationException("阴性宽域 Main 必须能真实接收 Frost 生产的长形 Jar 与阴液，并使 Pulse 可行。");
        var frostShapeRejected = false;
        try
        {
            _ = new GameSession().Launch(new LoadoutRequest(
                "frost-03", "yin-main", "yin-secondary", new[] { "pulse" }));
        }
        catch (ArgumentException)
        {
            frostShapeRejected = true;
        }
        if (!frostShapeRejected)
            throw new InvalidOperationException("Main 功法无法处理角色初始 Jar 形状时，必须在出战前拒绝构筑。");

        var yinConfigSession = new GameSession();
        var yinConfigState = yinConfigSession.Launch(new LoadoutRequest("storm-02", "yin-main", "starter-secondary", new[] { "pulse" }));
        var starterMain = yinConfigState.Workbenches.Single(item => item.CatalogId == "starter-main");
        var yinMain = yinConfigState.Workbenches.Single(item => item.CatalogId == "yin-main");
        if (yinConfigState.CharacterId != "storm-02" || yinConfigState.ActiveLiquidType != "Yin" ||
            yinConfigState.LoadoutFingerprint == initial.LoadoutFingerprint ||
            yinConfigState.WorkbenchSlots.Single(item => item.Id == "main").WorkbenchId != yinMain.Id)
            throw new InvalidOperationException("战前角色与功法选择必须决定本局 V3 初始化状态。");
        for (var i = 0; i < 60; i++) yinConfigSession.Tick();
        var yinResources = yinConfigSession.State();
        if (yinResources.ResourceJars.Count == 0 || yinResources.ResourceJars.Any(jar => jar.Element != "电") ||
            !yinConfigSession.TransferJarToWorkbench(
                yinResources.ResourceJars[0].JarId, "main", yinResources.ResourceJars[0].Type).Accepted)
            throw new InvalidOperationException("阴性功法替换测试没有获得并转移所需 Jar。");
        if (yinConfigSession.TransferLiquidToWorkbench("main", "Yang").Accepted ||
            !yinConfigSession.TransferLiquidToWorkbench("main", "Yin").Accepted ||
            !yinConfigSession.State().Skills.Single(skill => skill.Id == "pulse").Feasible)
            throw new InvalidOperationException("战前选择阴性角色与阴性 Main 后，应只生产并转移阴液。");
        if (yinConfigSession.State().Workbenches.Single(item => item.Id == starterMain.Id).SlotId is not null)
            throw new InvalidOperationException("卸载后的原功法实例必须保留在功法库中，而不是被销毁。");

        if (!initial.Events.Any(item => item.Kind == "LoadoutConfirmed") ||
            initial.LoadoutFingerprint is null || initial.SkillSlotAssignments is null ||
            !initial.SkillSlotAssignments.SequenceEqual(new[] { "pulse" }))
            throw new InvalidOperationException("战前构筑确认必须生成快照指纹并冻结快捷栏顺序。");
        if (initial.ActiveEffects.Count != 0)
            throw new InvalidOperationException("初始角色内功世界不应存在已释放的持续效果。");
        if (!initial.InnateAttributes.SequenceEqual(new[] { "Yang", "火" }))
            throw new InvalidOperationException("角色当前战前构筑应投影唯一激活液种与元素属性。");
        if (initial.Skills.Any(skill => skill.Feasible))
        {
            throw new InvalidOperationException("初始空世界不应把技能订单标记为可运行。");
        }

        for (var i = 0; i < 30; i++) session.Tick();
        if (session.State().ActiveEffects.Any(effect => effect.SkillId == "pulse"))
            throw new InvalidOperationException("持续效果必须在 30 个角色 World Tick 后自然结束。");

        for (var i = 0; i < 25 && session.State().ResourceJars.Count == 0; i++)
        {
            session.Tick();
        }
        for (var i = 0; i < 10; i++) session.Tick();

        var pulseResources = session.State();
        if (pulseResources.ResourceLiquids is null ||
            !pulseResources.ResourceLiquids.Any(item => item.Type == "Yang" && item.Count > 0) ||
            pulseResources.ResourceLiquids.Any(item => item.Type == "Yin" && item.Count > 0))
            throw new InvalidOperationException("角色 Resource 必须遵守单液体槽规则：当前只有阳液非零库存。");
        if (pulseResources.ResourceJars.Count == 0 || pulseResources.ResourceLiquidCount == 0)
            throw new InvalidOperationException("资源区没有同时生成元素 Jar 与当前液体槽资源。");
        if (pulseResources.ResourceJars.Any(jar => jar.Element != "火"))
            throw new InvalidOperationException("火属性角色生产的圆形 V3 Jar 必须投影为火元素。");
        if (!pulseResources.Events.Any(item => item.Kind == "JarProduced"))
            throw new InvalidOperationException("Jar 入账后必须产生可供弹珠表现消费的 JarProduced 事实。");

        var jarTransfer = session.TransferJarToWorkbench(
            pulseResources.ResourceJars[0].JarId, "main", pulseResources.ResourceJars[0].Type);
        var liquidTransfer = session.TransferLiquidToWorkbench("main", "Yang");
        if (!jarTransfer.Accepted || !liquidTransfer.Accepted)
            throw new InvalidOperationException("资源区向主工作台的真实转移失败。");

        if (!session.State().Skills.Single(skill => skill.Id == "pulse").Feasible)
            throw new InvalidOperationException("资源转移到主工作台后，脉冲订单仍不可行。");

        // 代价两套口径（ADR-0008 V8）：可行但未启动时只有预测，没有任何已发生事实。
        var preStartPulse = session.State().Skills.Single(skill => skill.Id == "pulse");
        if (preStartPulse.PredictedCost <= 0)
            throw new InvalidOperationException("可行订单必须向界面投影预计代价，不能缺失预测口径。");
        if (preStartPulse.ActualCost != 0)
            throw new InvalidOperationException("订单尚未启动，实际代价必须为零，不得用预计代价冒充已发生消耗。");

        var start = session.StartSkill("pulse", 1200, 900, 1400, 950);
        if (!start.Started)
        {
            throw new InvalidOperationException($"可行订单启动失败：{start.Message}");
        }

        var mainWorkbenchId = initial.Workbenches.Single(item => item.SlotId == "main").Id;
        var secondaryWorkbenchId = initial.Workbenches.Single(item => item.SlotId == "secondary").Id;
        var activeDetach = session.DetachWorkbench("main");
        if (activeDetach.Accepted || activeDetach.State.WorkbenchSlots.Single(slot => slot.Id == "main").State != "Occupied")
        {
            throw new InvalidOperationException("活动执行依赖主工作台时，卸载必须被 V3 拒绝。");
        }

        var runningActualCost = 0;
        for (var i = 0; i < 20 && !session.State().Events.Any(item =>
                 item.Kind == "SkillReleased" && item.SkillId == "pulse"); i++)
        {
            session.Tick();
            var midPulse = session.State().Skills.Single(skill => skill.Id == "pulse");
            // 代价两套口径（ADR-0008 V8）：执行进行中必须同时看到预计与实际，且实际已由事实产生。
            if (midPulse.Running && midPulse.ActualCost > 0)
            {
                runningActualCost = midPulse.ActualCost;
            }
        }

        if (runningActualCost <= 0)
            throw new InvalidOperationException("执行进行中技能投影未携带实际代价，界面无法区分预计与实际口径。");

        var released = session.State().Events.Any(item =>
            item.Kind == "SkillReleased" && item.SkillId == "pulse");
        if (!released)
        {
            throw new InvalidOperationException("V3 执行没有进入 Delivered，外部技能没有释放。");
        }

        var afterPulse = session.State();
        var pulseEffect = afterPulse.ActiveEffects.SingleOrDefault(effect => effect.SkillId == "pulse");
        if (pulseEffect is null || pulseEffect.DurationTicks != 30 || pulseEffect.RemainingTicks != 30 || pulseEffect.Element != "电")
            throw new InvalidOperationException("Delivered 后应创建由角色 World Tick 驱动的持续脉冲效果实例。");
        // Resource Zone may legitimately produce the next Jar during the same Host-Tick
        // window in which the previous Execution is delivered. Assert the consumed Workbench
        // liquid at the Delivered boundary below, rather than requiring the live Resource
        // inventory to remain empty after ongoing production has resumed.
        if (afterPulse.StoredLiquid != 0)
        {
            throw new InvalidOperationException("脉冲技能交付后，主功法工作台的液体应已由 V3 消耗。");
        }

        var pulseFlowKinds = afterPulse.FlowFrames.Select(frame => frame.Kind).ToHashSet(StringComparer.Ordinal);
        foreach (var expected in new[]
        {
            "ResourceGenerated", "ResourceTransferred", "OrderBecameFeasible", "OrderStarted",
            "V3:Locked", "V3:GateOpened", "V3:OperationApplied", "V3:Delivered", "SkillReleased"
        })
        {
            if (!pulseFlowKinds.Contains(expected))
                throw new InvalidOperationException($"资源流动回放缺少关键阶段：{expected}。");
        }

        var lockedFrame = afterPulse.FlowFrames.Last(frame => frame.Kind == "V3:Locked");
        if (lockedFrame.MainOccupiedJarCount == 0 || lockedFrame.MainReservedLiquid == 0)
            throw new InvalidOperationException("锁定事件快照没有显示 Jar 占用和液体预留。");

        var deliveredFrame = afterPulse.FlowFrames.Last(frame => frame.Kind == "V3:Delivered");
        if (deliveredFrame.MainStoredLiquid != 0 || deliveredFrame.MainQueueCount != 0)
            throw new InvalidOperationException("交付事件快照没有反映工作台液体消耗和队列完成。");
        if (lockedFrame.CommitId is null || lockedFrame.Zones is null ||
            lockedFrame.Zones.Single(zone => zone.Id == "main").Jars.All(jar => jar.ExecutionId is null) ||
            lockedFrame.Zones.Single(zone => zone.Id == "main").ReservedLiquidCount == 0)
            throw new InvalidOperationException("锁定帧没有保留 V3 提交身份、Jar 占用和液体预留的真实快照。");
        if (deliveredFrame.CommitId is null || deliveredFrame.Zones is null)
            throw new InvalidOperationException("Delivered 提交快照缺少提交身份或区域快照。");
        var lockedMainZone = lockedFrame.Zones.Single(zone => zone.Id == "main");
        if (lockedMainZone.Jars.Count == 0 || lockedMainZone.Jars.All(jar => jar.ExecutionId is null))
            throw new InvalidOperationException("Lock 提交必须证明输入 Jar 已进入 Main 并被当前 Execution 锁定。");
        var deliveredMainZone = deliveredFrame.Zones.Single(zone => zone.Id == "main");
        if (deliveredFrame.Zones.SelectMany(zone => zone.Jars).Any(jar => jar.ExecutionId is not null) ||
            deliveredMainZone.ReservedLiquidCount != 0)
            throw new InvalidOperationException("Delivered 提交必须证明所有 Jar 执行锁已释放，且 Main 液体预留已清空。");
        var deliveredJars = deliveredFrame.DeliveredJars ?? Array.Empty<FlowJarSnapshotDto>();
        Console.WriteLine($"V3 Delivered 交付产物：{string.Join("、", deliveredJars.Select(jar => jar.Shape + (jar.Liquid == "空" ? "" : "·" + jar.Liquid)))}");
        if (!deliveredJars.Any(jar => jar.Shape == "方" && jar.Element == "电"))
            throw new InvalidOperationException("Delivered 事件必须把方形 V3 Jar 投影为电元素。");

        for (var i = 0; i < 60 && session.State().ResourceJars.Count == 0; i++)
        {
            session.Tick();
        }

        var beforeMissionReward = session.State();
        if (beforeMissionReward.Mission.Completed ||
            beforeMissionReward.Skills.Single(skill => skill.Id == "beam").Unlocked)
            throw new InvalidOperationException("未完成任务前不应解锁光束技能石。");
        var lockedBeam = session.StartSkill("beam", 1500, 950, 1400, 950);
        if (lockedBeam.Started || !lockedBeam.Message.Contains("技能石", StringComparison.Ordinal))
            throw new InvalidOperationException("未解锁的 beam 技能不能启动 V3 Execution。");
        if (session.State().ActiveEffects.Any(effect => effect.SkillId == "beam"))
            throw new InvalidOperationException("未解锁或未 Delivered 的技能不能创建持续效果。");
        var waveOneClear = session.Tick(combatKills: 4).Mission;
        if (waveOneClear.Completed || waveOneClear.Kills != 4 || waveOneClear.Wave != 2 ||
            waveOneClear.WaveCount != 3 || waveOneClear.WaveKills != 0 || waveOneClear.WaveKillGoal != 4)
            throw new InvalidOperationException("第一阶段清除后应进入第二阶段，任务不能提前结算。");

        var waveTwoClear = session.Tick(combatKills: 4).Mission;
        if (waveTwoClear.Completed || waveTwoClear.Kills != 8 || waveTwoClear.Wave != 3 ||
            waveTwoClear.WaveKills != 0)
            throw new InvalidOperationException("第二阶段清除后应进入第三阶段，任务不能提前结算。");

        var missionState = session.Tick(combatKills: 4).Mission;
        var afterMissionReward = session.State();
        if (!missionState.Completed || missionState.Kills != 12 || missionState.Wave != 3 ||
            missionState.WaveKills != 4 || missionState.PulseDeliveries != 1 ||
            missionState.UnlockedSkillSlots != 3 ||
            !afterMissionReward.Skills.Single(skill => skill.Id == "beam").Unlocked ||
            !afterMissionReward.Events.Any(item => item.Kind == "MissionCompleted") ||
            !afterMissionReward.Events.Any(item => item.Kind == "SkillStoneUnlocked"))
            throw new InvalidOperationException("三阶段击杀目标与脉冲交付完成后，任务奖励没有解锁光束技能石和第三技能槽。");

        // 高级订单必须在战前就能直接选：拥有、可装配、需求行投影到卡片，未交付前不得有实际代价。
        session.Reset();
        var advancedRun = session.Launch(new LoadoutRequest("ranger-01", "starter-main", "starter-secondary",
            new[] { "pulse", "skill.star-barrage" }));
        var advancedSkill = advancedRun.Skills.Single(skill => skill.Id == "skill.star-barrage");
        var pulseDemand = advancedRun.Skills.Single(skill => skill.Id == "pulse").Demand;
        if (!advancedRun.SkillSlotAssignments!.SequenceEqual(new[] { "pulse", "skill.star-barrage" }) ||
            !advancedSkill.Unlocked || advancedSkill.Demand is null || advancedSkill.Demand.Count != 4 ||
            advancedSkill.Demand.Sum(line => line.Count) != 8 || advancedSkill.TotalJars != 8 ||
            advancedSkill.EffectKind != "Fan" || advancedSkill.FanCount != 5 || advancedSkill.Tier != "High" ||
            advancedSkill.ActualCost != 0 ||
            pulseDemand is null || pulseDemand.Count != 1 || pulseDemand[0].Shape != "方" ||
            pulseDemand[0].Liquid != "空" || pulseDemand[0].Count != 1)
            throw new InvalidOperationException("高级订单必须能直接装配，并把完整需求行（形状/液性/件数）投影到界面。");

        session.Reset();
        var secondRun = session.Launch(new LoadoutRequest("ranger-01", "starter-main", "starter-secondary", new[] { "beam", "pulse" }));
        if (!secondRun.SkillSlotAssignments!.SequenceEqual(new[] { "beam", "pulse" }) ||
            !secondRun.Skills.Single(skill => skill.Id == "beam").Unlocked)
            throw new InvalidOperationException("已获得技能石与第二技能槽后，战前快捷栏必须允许装备并调整技能顺序。");
        session.Reset();
        var sparseHotbarRun = session.Launch(new LoadoutRequest("ranger-01", "starter-main", "starter-secondary", new[] { "", "pulse" }));
        if (!sparseHotbarRun.SkillSlotAssignments!.SequenceEqual(new[] { "", "pulse" }))
            throw new InvalidOperationException("快捷栏必须保留空槽位置；第二格 Pulse 不能被压缩到第一格。");
        session.Reset();
        var beamRun = session.Launch(new LoadoutRequest("ranger-01", "starter-main", "starter-secondary", new[] { "beam", "pulse" }));
        if (!beamRun.SkillSlotAssignments!.SequenceEqual(new[] { "beam", "pulse" }) ||
            !beamRun.Skills.Single(skill => skill.Id == "beam").Unlocked)
            throw new InvalidOperationException("已获得技能石与第二技能槽后，战前快捷栏必须允许装备并调整技能顺序。");
        mainWorkbenchId = beamRun.Workbenches.Single(item => item.SlotId == "main").Id;
        secondaryWorkbenchId = beamRun.Workbenches.Single(item => item.SlotId == "secondary").Id;
        for (var i = 0; i < 60 && session.State().ResourceJars.Count == 0; i++) session.Tick();
        var beamResources = session.State();
        if (beamResources.ResourceJars.Count == 0 || beamResources.ResourceLiquidCount == 0)
            throw new InvalidOperationException("第二轮技能所需资源没有进入资源区。");
        var beamJarTransfer = session.TransferJarToWorkbench(
            beamResources.ResourceJars[0].JarId, "main", beamResources.ResourceJars[0].Type);
        var beamLiquidTransfer = session.TransferLiquidToWorkbench("main", "Yang");
        if (!beamJarTransfer.Accepted || !beamLiquidTransfer.Accepted ||
            !session.State().Skills.Single(skill => skill.Id == "beam").Feasible)
            throw new InvalidOperationException("资源转入 Secondary 后，光束订单应变为可行。");

        if (!session.DetachWorkbench("secondary").Accepted ||
            session.State().Skills.Single(skill => skill.Id == "beam").Feasible)
            throw new InvalidOperationException("卸载 Secondary 后，依赖它的光束订单必须变为不可行。");
        if (!session.AttachWorkbench("secondary", secondaryWorkbenchId).Accepted ||
            !session.State().Skills.Single(skill => skill.Id == "beam").Feasible)
            throw new InvalidOperationException("重新装配同一 Secondary 实例后，光束订单应恢复可行。");

        var beamStart = session.StartSkill("beam", 1500, 900, 1400, 950);
        if (!beamStart.Started)
        {
            throw new InvalidOperationException($"光束订单启动失败：{beamStart.Message}");
        }

        for (var i = 0; i < 20 && !session.State().Events.Any(item =>
                 item.Kind == "SkillReleased" && item.SkillId == "beam"); i++)
        {
            session.Tick();
        }

        var beamEvent = session.State().Events.SingleOrDefault(item =>
            item.Kind == "SkillReleased" && item.SkillId == "beam");
        if (beamEvent is null)
        {
            throw new InvalidOperationException("光束订单没有完成交付。");
        }

        if (beamEvent.OriginX != 1400 || beamEvent.OriginY != 950 ||
            beamEvent.X != 1500 || beamEvent.Y != 900)
        {
            throw new InvalidOperationException("光束交付事件没有保留启动时冻结的起点和目标点。");
        }
        var beamDeliveredFrame = session.State().FlowFrames.Last(frame =>
            frame.Kind == "V3:Delivered" && frame.SkillId == "beam");
        if (beamDeliveredFrame.DeliveredJars is null ||
            !beamDeliveredFrame.DeliveredJars.Any(jar => jar.Shape == "长" && jar.Element == "冰"))
            throw new InvalidOperationException("Secondary 工作台交付的长形 V3 Jar 必须投影为冰元素。");
        var beamEffect = session.State().ActiveEffects.SingleOrDefault(effect => effect.SkillId == "beam");
        if (beamEffect is null || beamEffect.DurationTicks != 20 || beamEffect.RemainingTicks != 20 || beamEffect.Element != "冰")
            throw new InvalidOperationException("Beam Delivered 后应创建 20 Tick 的持续光束效果。");
        for (var i = 0; i < 20; i++) session.Tick();
        if (session.State().ActiveEffects.Any(effect => effect.SkillId == "beam"))
            throw new InvalidOperationException("光束持续效果必须在 20 个角色 World Tick 后自然结束。");

        var mainBeforeMove = session.State().Workbenches.Single(item => item.Id == mainWorkbenchId);
        var occupiedAttach = session.AttachWorkbench("secondary", mainWorkbenchId);
        if (occupiedAttach.Accepted)
        {
            throw new InvalidOperationException("不能把工作台装配到已占用的槽位。");
        }

        if (!session.DetachWorkbench("main").Accepted ||
            !session.DetachWorkbench("secondary").Accepted)
        {
            throw new InvalidOperationException("空闲工作台应允许卸载。");
        }

        var move = session.AttachWorkbench("secondary", mainWorkbenchId);
        if (!move.Accepted)
        {
            throw new InvalidOperationException($"卸载后的工作台无法装配到另一个槽位：{move.Message}");
        }

        var movedWorkbench = move.State.Workbenches.Single(item => item.Id == mainWorkbenchId);
        if (movedWorkbench.SlotId != "secondary" ||
            movedWorkbench.StoredLiquidCount != mainBeforeMove.StoredLiquidCount ||
            movedWorkbench.JarCount != mainBeforeMove.JarCount)
        {
            throw new InvalidOperationException("工作台换位后，身份或实例资源没有保留。");
        }

        if (!session.DetachWorkbench("secondary").Accepted ||
            !session.AttachWorkbench("main", mainWorkbenchId).Accepted ||
            !session.AttachWorkbench("secondary", secondaryWorkbenchId).Accepted)
        {
            throw new InvalidOperationException("工作台应能重新装回原槽位。");
        }

        Console.WriteLine("FPS World V3 integration smoke test: PASS");
        Console.WriteLine("Verified: feasibility -> TryStart -> scheduler progression -> resource consumption -> skill release.\nVerified: active-execution detach rejection -> empty slots -> WorkbenchId move -> resource retention -> reattach.");
    }
}
