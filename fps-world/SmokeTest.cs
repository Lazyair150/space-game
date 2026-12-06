namespace FpsWorld;

internal static class SmokeTest
{
    public static void Run()
    {
        var session = new GameSession();
        var initial = session.State();
        if (initial.Skills.Any(skill => skill.Feasible))
        {
            throw new InvalidOperationException("初始空世界不应把技能订单标记为可运行。");
        }

        for (var i = 0; i < 25 && !session.State().Skills.Any(skill => skill.Id == "pulse" && skill.Feasible); i++)
        {
            session.Tick();
        }

        if (!session.State().Skills.Single(skill => skill.Id == "pulse").Feasible)
        {
            throw new InvalidOperationException("外部时钟生成 Jar 与阳液后，脉冲订单仍不可行。");
        }

        var start = session.StartSkill("pulse", 1200, 900, 1400, 950);
        if (!start.Started)
        {
            throw new InvalidOperationException($"可行订单启动失败：{start.Message}");
        }

        for (var i = 0; i < 20 && !session.State().Events.Any(item =>
                 item.Kind == "SkillReleased" && item.SkillId == "pulse"); i++)
        {
            session.Tick();
        }

        var released = session.State().Events.Any(item =>
            item.Kind == "SkillReleased" && item.SkillId == "pulse");
        if (!released)
        {
            throw new InvalidOperationException("V3 执行没有进入 Delivered，外部技能没有释放。");
        }

        var afterPulse = session.State();
        if (afterPulse.FreeJars != 0 || afterPulse.StoredLiquid != 0)
        {
            throw new InvalidOperationException("脉冲技能交付后，Jar 与阳液资源应已被 V3 消耗。");
        }

        for (var i = 0; i < 25 && !session.State().Skills.Single(skill => skill.Id == "beam").Feasible; i++)
        {
            session.Tick();
        }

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

        Console.WriteLine("FPS World V3 integration smoke test: PASS");
        Console.WriteLine("Verified: feasibility -> TryStart -> scheduler progression -> resource consumption -> skill release.");
    }
}
