# space-game

## 当前 ATB 游戏启动方式

启动当前 ATB（ATB Next）：

```bat
atb-demo\play.bat
```

`atb-demo\play.bat` 使用 `atb-demo\next\src\AtbDuel.Host`（端口 5188），是当前唯一主开发入口；`play.bat --help` 查看参数。

## 质量门禁

```bat
atb-demo\verify.bat --no-pause
```

仅验证 `atb-demo\next`：Debug/Release 构建、内容包校验以及全部 10 个 xunit v3 测试项目。

## 历史归档

- `archive/atb-prototype-m0-m5`：冻结的 M0–M5 旧 ATB 原型，只读历史参考，不参与当前主线和默认质量门禁。
  - 旧原型启动入口：`archive/atb-prototype-m0-m5/run.bat`（端口 5180）。
  - 旧原型独立验证：`archive/atb-prototype-m0-m5/verify-legacy.bat --no-pause`。
- `v3`：独立 V3 工作线，详见其自身目录说明。
