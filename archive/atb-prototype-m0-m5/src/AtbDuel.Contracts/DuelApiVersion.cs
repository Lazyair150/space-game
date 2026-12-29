namespace AtbDuel.Contracts;

/// <summary>
/// 公开契约版本。任何公开类型/成员的增删或语义变化都必须先更新本版本并同步
/// docs 与公开面快照测试，不允许静默改变契约。
/// </summary>
public static class DuelApiVersion
{
    public const int Major = 1;
    public const int Minor = 0;
    public const int Patch = 0;
    public const string Version = "1.0.0-preview.1";
}
