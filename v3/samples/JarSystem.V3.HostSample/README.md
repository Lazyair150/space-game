# V3 Host Sample

这是一个最小的 .NET 宿主示例。它只引用 `JarSystem.V3.Runtime`，通过 `JarSystem.V3.Contracts` 的稳定 ID、DTO 和命令结果操作 V3；不引用 `JarSystem.V3.Core`，也不直接持有 World、Zone、Workbench、Jar 或 Execution 实例。

运行：

```powershell
dotnet run --project v3/samples/JarSystem.V3.HostSample/JarSystem.V3.HostSample.csproj
```

示例流程：

1. 创建一个 V3 World Session 和主工作台。
2. 创建 Jar，并按 Workbench ID 转移。
3. 创建订单需求。
4. 显式推进 Scheduler，直到执行结束。
5. 使用 ExecutionHandle 查询执行结果。
6. 捕获不可变世界快照。

该示例用于验证 API 边界和基本生命周期，不代表 Godot 适配器或存档系统已经完成。


## 外部身份映射

示例通过 HostIdentityRegistry 将宿主自有业务键（例如 player-001/main-workbench、mission-001/staged-jar）映射为 V3WorkbenchId、V3JarId 和 V3ExecutionHandle。该映射只存在于宿主层；Core 不引用宿主实体 ID，也不保存游戏对象引用。若 Jar 被 V3 成功移除，宿主应同步 ForgetJar 并释放对应业务映射。
