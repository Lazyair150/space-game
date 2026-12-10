# V3 全仓 C# 词法符号与成员引用索引

- 扫描基线：51d54acfea39b5a7edb63d69681e2be10a7e0ceb
- 覆盖：121 个 C# 文件（生产 65，测试 56）。
- 词法提取结果：373 个类型声明；1260 个方法式声明候选；557 个字段/属性式成员声明候选。
- 方法式声明和字段/属性式声明由行级词法规则提取，不是 Roslyn 绑定后的 ISymbol；record primary constructor、表达式成员、重载、扩展方法、方法组、框架回调、JSON/DI/HTTP 动态绑定可能产生误计。
- Occurrences 是全仓标识符文本出现次数（方法名额外要求后跟左括号），包含注释/字符串；Files 是出现文件数。它用于候选筛选，不是语义调用图，也不是删除授权。
- 所有路径和行号对应上述固定 SHA；后续源码变化必须重新生成。

## 类型声明

| Type | Definition | Lexical occurrences | Files |
|---|---|---:|---:|
| ElementKind | fps-world/ElementJarMapping.cs:7 | 21 | 4 |
| ElementJarMapping | fps-world/ElementJarMapping.cs:14 | 17 | 3 |
| GameSession | fps-world/GameSession.cs:12 | 17 | 3 |
| SkillRuntime | fps-world/GameSession.cs:1061 | 7 | 1 |
| SkillTargetDto | fps-world/GameSession.cs:1084 | 2 | 2 |
| StartSkillResult | fps-world/GameSession.cs:1086 | 12 | 1 |
| SkillDemandDto | fps-world/GameSession.cs:1089 | 3 | 1 |
| SkillStateDto | fps-world/GameSession.cs:1096 | 3 | 1 |
| FlowFrameDto | fps-world/GameSession.cs:1123 | 5 | 1 |
| FlowZoneSnapshotDto | fps-world/GameSession.cs:1158 | 4 | 1 |
| FlowJarSnapshotDto | fps-world/GameSession.cs:1174 | 6 | 2 |
| FlowReservationSnapshotDto | fps-world/GameSession.cs:1175 | 3 | 1 |
| FlowQueueEntrySnapshotDto | fps-world/GameSession.cs:1176 | 3 | 1 |
| FlowWorkbenchSnapshotDto | fps-world/GameSession.cs:1177 | 3 | 1 |
| GameEventDto | fps-world/GameSession.cs:1185 | 4 | 1 |
| ActiveSkillEffectDto | fps-world/GameSession.cs:1202 | 4 | 1 |
| SchedulerStateDto | fps-world/GameSession.cs:1218 | 4 | 1 |
| WorkbenchChangeResult | fps-world/GameSession.cs:1225 | 10 | 1 |
| ResourceTransferResult | fps-world/GameSession.cs:1227 | 12 | 1 |
| ResourceJarStateDto | fps-world/GameSession.cs:1229 | 3 | 1 |
| ResourceLiquidStateDto | fps-world/GameSession.cs:1230 | 7 | 1 |
| WorkbenchSlotStateDto | fps-world/GameSession.cs:1232 | 4 | 1 |
| WorkbenchStateDto | fps-world/GameSession.cs:1239 | 3 | 1 |
| GameStateDto | fps-world/GameSession.cs:1256 | 11 | 1 |
| MissionStateDto | fps-world/GameSession.cs:1284 | 3 | 1 |
| CharacterDefinition | fps-world/LoadoutCatalog.cs:5 | 7 | 2 |
| LoadoutRequest | fps-world/LoadoutCatalog.cs:24 | 13 | 4 |
| LoadoutSnapshot | fps-world/LoadoutCatalog.cs:30 | 3 | 2 |
| TickRequest | fps-world/Program.cs:69 | 2 | 1 |
| WorkbenchAttachDto | fps-world/Program.cs:70 | 2 | 1 |
| ResourceJarTransferDto | fps-world/Program.cs:71 | 2 | 1 |
| ResourceLiquidTransferDto | fps-world/Program.cs:72 | 2 | 1 |
| SkillEffectArchetype | fps-world/SkillBlueprintCatalog.cs:10 | 11 | 1 |
| SkillBlueprint | fps-world/SkillBlueprintCatalog.cs:23 | 12 | 1 |
| SkillBlueprintCatalog | fps-world/SkillBlueprintCatalog.cs:43 | 9 | 2 |
| SkillDemandLine | fps-world/SkillCatalog.cs:6 | 8 | 2 |
| SkillTier | fps-world/SkillCatalog.cs:9 | 10 | 2 |
| SkillPolarity | fps-world/SkillCatalog.cs:17 | 13 | 2 |
| SkillProfile | fps-world/SkillCatalog.cs:25 | 4 | 1 |
| SkillEffectKind | fps-world/SkillCatalog.cs:36 | 11 | 2 |
| SkillDefinition | fps-world/SkillCatalog.cs:58 | 11 | 2 |
| SkillCatalog | fps-world/SkillCatalog.cs:95 | 15 | 4 |
| SmokeTest | fps-world/SmokeTest.cs:5 | 2 | 2 |
| WorkbenchPresetDefinition | fps-world/WorkbenchCatalog.cs:9 | 13 | 2 |
| WorkbenchCatalog | fps-world/WorkbenchCatalog.cs:36 | 14 | 3 |
| HostIdentityRegistry | v3/samples/JarSystem.V3.HostSample/HostIdentityRegistry.cs:7 | 2 | 2 |
| V3Zone | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:4 | 301 | 19 |
| V3Liquid | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:12 | 372 | 24 |
| V3OrderType | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:19 | 49 | 15 |
| V3ExecutionState | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:25 | 27 | 9 |
| V3ErrorCode | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:39 | 95 | 11 |
| V3WorldId | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:56 | 15 | 3 |
| V3WorkbenchId | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:62 | 27 | 7 |
| V3JarId | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:68 | 71 | 11 |
| V3ExecutionHandle | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:74 | 32 | 8 |
| V3ShapeDefinition | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:81 | 42 | 6 |
| V3JarType | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:83 | 156 | 19 |
| V3WorkbenchDefinition | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:86 | 28 | 16 |
| V3InitialJar | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:100 | 33 | 9 |
| V3WorldOptions | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:103 | 75 | 17 |
| V3ResourceAddress | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:115 | 156 | 19 |
| V3OrderRequest | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:122 | 48 | 14 |
| V3OrderActionKind | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:126 | 9 | 4 |
| V3OrderJarRequirement | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:133 | 12 | 3 |
| V3OrderLiquidRequirement | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:139 | 7 | 3 |
| V3OrderActionPreview | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:144 | 9 | 3 |
| V3OrderPreview | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:161 | 10 | 4 |
| V3CommandResult | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:179 | 81 | 8 |
| V3JarSnapshot | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:196 | 7 | 3 |
| V3LiquidStock | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:207 | 8 | 4 |
| V3Reservation | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:214 | 8 | 4 |
| V3ZoneSnapshot | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:216 | 18 | 4 |
| V3WorkbenchQueueEntry | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:231 | 7 | 3 |
| V3WorkbenchSnapshot | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:238 | 14 | 4 |
| V3ExecutionSnapshot | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:261 | 11 | 5 |
| V3DeliveredJar | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:275 | 8 | 4 |
| V3ExecutionJarMove | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:282 | 7 | 3 |
| V3ExecutionJarChange | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:292 | 7 | 3 |
| V3ExecutionJar | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:302 | 7 | 3 |
| V3ExecutionLiquidMove | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:308 | 6 | 3 |
| V3ExecutionJarTransfer | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:311 | 6 | 3 |
| V3ExecutionLiquidReservationChange | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:312 | 7 | 3 |
| V3ExecutionJarLockChange | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:314 | 7 | 3 |
| V3ExecutionQueueEntryCancellation | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:316 | 6 | 3 |
| V3ExecutionQueueEntryEnqueue | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:318 | 7 | 4 |
| V3ExecutionPendingResultDiscard | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:320 | 6 | 3 |
| V3ExecutionQueueResultProduction | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:322 | 7 | 4 |
| V3ExecutionQueueResultConsumption | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:332 | 7 | 4 |
| V3ExecutionQueueCancellationChange | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:334 | 7 | 3 |
| V3ExecutionStepCheck | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:341 | 6 | 3 |
| V3ExecutionEvent | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:349 | 7 | 3 |
| V3CommitRecord | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:386 | 9 | 4 |
| V3SchedulerTick | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:397 | 9 | 3 |
| V3SchedulerRun | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:404 | 6 | 3 |
| V3WorldSnapshot | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:409 | 12 | 7 |
| V3StateChangedEventArgs | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:421 | 8 | 4 |
| V3ApiVersion | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:436 | 6 | 4 |
| CommitPhase | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:4 | 40 | 9 |
| ICommitFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:20 | 63 | 14 |
| ExecutionBoundFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:27 | 26 | 9 |
| ExecutionDeliveredFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:33 | 13 | 6 |
| AttemptSucceededFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:42 | 8 | 4 |
| QueueEnqueuedFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:48 | 9 | 5 |
| WorkbenchOperationAppliedFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:57 | 6 | 5 |
| QueueResultProducedFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:70 | 10 | 3 |
| QueueResultConsumedFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:84 | 5 | 5 |
| QueueCancellation | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:90 | 5 | 2 |
| QueueCancelledFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:97 | 7 | 5 |
| OrderFulfilledFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:106 | 10 | 4 |
| WorkbenchAttachedFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:112 | 5 | 5 |
| WorkbenchDetachedFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:123 | 7 | 6 |
| GateOpenedFact | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:135 | 11 | 5 |
| FaultSite | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:147 | 8 | 3 |
| CommitContext | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:156 | 40 | 11 |
| CommitEnvelope | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:169 | 15 | 5 |
| CommitFaultRecord | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:229 | 5 | 3 |
| CommitExpanders | v3/src/JarSystem.V3.Core/Domain/CommitExpanders.cs:7 | 4 | 4 |
| WorldIncarnationId | v3/src/JarSystem.V3.Core/Domain/CommitIdentity.cs:7 | 12 | 5 |
| CommitId | v3/src/JarSystem.V3.Core/Domain/CommitIdentity.cs:18 | 165 | 26 |
| CommitIdentity | v3/src/JarSystem.V3.Core/Domain/CommitIdentity.cs:28 | 9 | 5 |
| BusinessIntentKind | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:7 | 12 | 3 |
| PrimitiveOpKind | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:18 | 8 | 1 |
| StopReason | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:29 | 20 | 6 |
| DependencyKind | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:36 | 12 | 4 |
| ReadDependency | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:46 | 16 | 5 |
| BusinessIntent | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:52 | 19 | 5 |
| FactCandidate | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:58 | 12 | 4 |
| FactDraft | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:61 | 10 | 3 |
| PrimitiveOp | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:64 | 21 | 4 |
| JarTransferOp | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:66 | 5 | 4 |
| ReservedLiquidTransferOp | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:69 | 5 | 4 |
| ExecutionStampOp | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:72 | 4 | 3 |
| LiquidReserveOp | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:75 | 3 | 2 |
| AssignExecutionIdOp | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:78 | 6 | 3 |
| JarDeliverOp | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:81 | 3 | 2 |
| ExpansionResult | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:85 | 21 | 6 |
| ExpansionOutcome | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:124 | 12 | 2 |
| ICommitParticipant | v3/src/JarSystem.V3.Core/Domain/CommitParticipant.cs:7 | 20 | 8 |
| LedgerPhase | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:10 | 28 | 1 |
| IntentLedger | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:25 | 10 | 5 |
| Jar | v3/src/JarSystem.V3.Core/Domain/Jar.cs:8 | 805 | 83 |
| JarId | v3/src/JarSystem.V3.Core/Domain/JarId.cs:17 | 107 | 20 |
| JarType | v3/src/JarSystem.V3.Core/Domain/JarType.cs:7 | 278 | 49 |
| JarTypeId | v3/src/JarSystem.V3.Core/Domain/JarTypeId.cs:7 | 111 | 13 |
| LiquidMark | v3/src/JarSystem.V3.Core/Domain/LiquidMark.cs:4 | 951 | 65 |
| OrderType | v3/src/JarSystem.V3.Core/Domain/OrderType.cs:4 | 264 | 42 |
| ShapeId | v3/src/JarSystem.V3.Core/Domain/ShapeId.cs:7 | 152 | 30 |
| JarShapeKind | v3/src/JarSystem.V3.Core/Domain/ShapeId.cs:60 | 50 | 3 |
| Workbench | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:9 | 470 | 56 |
| WorkbenchId | v3/src/JarSystem.V3.Core/Domain/WorkbenchId.cs:11 | 123 | 27 |
| WorkbenchOperationKind | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperation.cs:3 | 52 | 11 |
| WorkbenchOperation | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperation.cs:11 | 107 | 23 |
| WorkbenchQueueEntry | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:6 | 20 | 7 |
| WorkbenchHeadResult | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:12 | 33 | 6 |
| WorkbenchOperationCheck | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:39 | 10 | 2 |
| WorkbenchQueueEntryIdentity | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:52 | 4 | 2 |
| WorkbenchPendingResultIdentity | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:56 | 4 | 2 |
| WorkbenchQueueCancellation | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:60 | 3 | 1 |
| WorkbenchOperationQueue | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:71 | 19 | 7 |
| SlotState | v3/src/JarSystem.V3.Core/Domain/WorkbenchSlot.cs:4 | 29 | 8 |
| SlotRejectionCode | v3/src/JarSystem.V3.Core/Domain/WorkbenchSlot.cs:17 | 73 | 13 |
| SlotCheck | v3/src/JarSystem.V3.Core/Domain/WorkbenchSlot.cs:36 | 21 | 2 |
| ResourceRef | v3/src/JarSystem.V3.Core/Domain/World.cs:9 | 29 | 4 |
| World | v3/src/JarSystem.V3.Core/Domain/World.cs:22 | 375 | 67 |
| PublicCommitObserver | v3/src/JarSystem.V3.Core/Domain/World.cs:909 | 2 | 1 |
| PublicCommitSubscription | v3/src/JarSystem.V3.Core/Domain/World.cs:938 | 2 | 1 |
| WorldCommandRejection | v3/src/JarSystem.V3.Core/Domain/WorldCommandResult.cs:4 | 128 | 16 |
| WorldCommandResult | v3/src/JarSystem.V3.Core/Domain/WorldCommandResult.cs:22 | 207 | 21 |
| QueueVersionInfo | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:4 | 13 | 5 |
| CommitInfo | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:12 | 24 | 6 |
| CommitObservationDiagnostics | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:28 | 4 | 3 |
| ZoneCommitInfo | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:35 | 12 | 4 |
| LiquidStockSnapshot | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:44 | 5 | 3 |
| LiquidReservationDetailSnapshot | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:46 | 5 | 3 |
| WorldResourceSnapshot | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:53 | 21 | 7 |
| ZoneResourceSnapshot | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:57 | 7 | 4 |
| JarResourceSnapshot | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:79 | 7 | 4 |
| LiquidReservationSnapshot | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:87 | 12 | 7 |
| WorkbenchResourceSnapshot | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:95 | 5 | 3 |
| WorkbenchQueueEntrySnapshot | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:108 | 4 | 3 |
| IWorldCommitObserver | v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs:119 | 17 | 6 |
| WorldCommitRecord | v3/src/JarSystem.V3.Core/Domain/WorldCommitRecord.cs:7 | 7 | 4 |
| WorldChangedZone | v3/src/JarSystem.V3.Core/Domain/WorldCommitRecord.cs:20 | 3 | 2 |
| TransitionKind | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:9 | 118 | 19 |
| WorldTransitionScope | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:37 | 50 | 7 |
| ZoneCheck | v3/src/JarSystem.V3.Core/Domain/Zone.cs:6 | 41 | 1 |
| ReservedLiquidCheck | v3/src/JarSystem.V3.Core/Domain/Zone.cs:14 | 9 | 1 |
| Zone | v3/src/JarSystem.V3.Core/Domain/Zone.cs:30 | 406 | 55 |
| ExecutionState | v3/src/JarSystem.V3.Core/Solving/Execution.cs:8 | 203 | 23 |
| ExecutionEventKind | v3/src/JarSystem.V3.Core/Solving/Execution.cs:23 | 98 | 9 |
| ExecutionStepCheck | v3/src/JarSystem.V3.Core/Solving/Execution.cs:37 | 45 | 1 |
| JarMove | v3/src/JarSystem.V3.Core/Solving/Execution.cs:46 | 5 | 1 |
| JarChange | v3/src/JarSystem.V3.Core/Solving/Execution.cs:49 | 7 | 1 |
| LiquidMove | v3/src/JarSystem.V3.Core/Solving/Execution.cs:52 | 13 | 4 |
| JarTransferSummary | v3/src/JarSystem.V3.Core/Solving/Execution.cs:55 | 3 | 1 |
| LiquidReservationChange | v3/src/JarSystem.V3.Core/Solving/Execution.cs:56 | 14 | 1 |
| JarLockChange | v3/src/JarSystem.V3.Core/Solving/Execution.cs:58 | 6 | 1 |
| QueueEntryCancellation | v3/src/JarSystem.V3.Core/Solving/Execution.cs:60 | 3 | 1 |
| QueueEntryEnqueue | v3/src/JarSystem.V3.Core/Solving/Execution.cs:61 | 4 | 2 |
| PendingWorkbenchResultDiscard | v3/src/JarSystem.V3.Core/Solving/Execution.cs:62 | 3 | 1 |
| QueueResultProduction | v3/src/JarSystem.V3.Core/Solving/Execution.cs:64 | 14 | 2 |
| QueueResultConsumption | v3/src/JarSystem.V3.Core/Solving/Execution.cs:67 | 14 | 2 |
| QueueCancellationChange | v3/src/JarSystem.V3.Core/Solving/Execution.cs:68 | 4 | 1 |
| ExecutionEvent | v3/src/JarSystem.V3.Core/Solving/Execution.cs:76 | 23 | 2 |
| Execution | v3/src/JarSystem.V3.Core/Solving/Execution.cs:113 | 142 | 32 |
| ModelAction | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:7 | 10 | 4 |
| GateAction | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:17 | 15 | 7 |
| WorkbenchAction | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:58 | 14 | 6 |
| PhaseAdvanceAction | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:70 | 7 | 7 |
| ModelPlan | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:76 | 8 | 4 |
| ModelFeasibilityMatcher | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityMatcher.cs:10 | 4 | 3 |
| ModelJarLineage | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:10 | 51 | 8 |
| ModelFeasibilityPath | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:21 | 40 | 11 |
| ModelFeasibilityResult | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:305 | 6 | 2 |
| ModelFeasibilityPlanner | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:327 | 2 | 2 |
| ModelFeasibilityQuantitySolver | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityQuantitySolver.cs:12 | 4 | 2 |
| SourceKey | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityQuantitySolver.cs:14 | 9 | 1 |
| DemandGroupState | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityQuantitySolver.cs:16 | 2 | 1 |
| PrefixMemo | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityQuantitySolver.cs:20 | 3 | 1 |
| ModelDemandRuleGroup | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:10 | 7 | 2 |
| ModelWorkbenchRuleSpace | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:28 | 7 | 2 |
| ModelFeasibilityRuleSpace | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:60 | 20 | 6 |
| ModelFeasibilitySearchMetrics | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilitySearchMetrics.cs:4 | 15 | 5 |
| ModelPlanner | v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:10 | 88 | 11 |
| ModelJar | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:7 | 32 | 9 |
| ModelWorkbench | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:13 | 13 | 3 |
| ModelBoundary | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:112 | 9 | 4 |
| StageRequirement | v3/src/JarSystem.V3.Core/Solving/Model/ModelStage.cs:9 | 7 | 1 |
| ModelStage | v3/src/JarSystem.V3.Core/Solving/Model/ModelStage.cs:21 | 6 | 2 |
| StageCheckResult | v3/src/JarSystem.V3.Core/Solving/Model/ModelStage.cs:24 | 6 | 2 |
| ModelStages | v3/src/JarSystem.V3.Core/Solving/Model/ModelStage.cs:31 | 3 | 3 |
| ModelState | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:11 | 109 | 14 |
| ModelStateTransitions | v3/src/JarSystem.V3.Core/Solving/Model/ModelStateTransitions.cs:8 | 3 | 2 |
| ModelWorkbenchLiquidState | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorkbenchLiquidScheduler.cs:9 | 4 | 1 |
| ModelWorkbenchLiquidScheduler | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorkbenchLiquidScheduler.cs:44 | 2 | 2 |
| ModelWorld | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:8 | 19 | 10 |
| OrderOutcome | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:11 | 12 | 1 |
| OrderReadout | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:19 | 12 | 3 |
| MonitorEventKind | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:52 | 11 | 3 |
| MonitorEvent | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:60 | 8 | 2 |
| MonitorSnapshot | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:62 | 3 | 2 |
| Monitor | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:72 | 31 | 13 |
| OrderDemand | v3/src/JarSystem.V3.Core/Solving/OrderDemand.cs:10 | 153 | 40 |
| OrderTier | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:8 | 30 | 2 |
| OrderPolarity | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:16 | 26 | 2 |
| OrderDemandLine | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:24 | 11 | 2 |
| OrderProfile | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:27 | 4 | 1 |
| OrderTemplate | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:38 | 9 | 1 |
| OrderLibrary | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:70 | 55 | 5 |
| OrderStatus | v3/src/JarSystem.V3.Core/Solving/OrderStatus.cs:7 | 32 | 2 |
| OrderStatusMapper | v3/src/JarSystem.V3.Core/Solving/OrderStatus.cs:37 | 12 | 2 |
| WorldInvariants | v3/src/JarSystem.V3.Core/Solving/WorldInvariants.cs:9 | 10 | 3 |
| WorldMonitor | v3/src/JarSystem.V3.Core/Solving/WorldMonitor.cs:12 | 15 | 4 |
| SchedulerStep | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:7 | 6 | 2 |
| SchedulerTick | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:15 | 24 | 9 |
| SchedulerRun | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:21 | 4 | 1 |
| WorldScheduler | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:29 | 37 | 13 |
| V3WorldSession | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:12 | 123 | 19 |
| SupplyProducerKind | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:8 | 19 | 2 |
| SupplyProducerStatus | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:9 | 8 | 2 |
| SupplyProducerSnapshot | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:11 | 10 | 1 |
| SupplyDeliveryRecord | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:30 | 4 | 1 |
| SupplyCycleSnapshot | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:38 | 4 | 1 |
| ResourceSourceLedgerEntry | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:43 | 3 | 1 |
| ResourceSupplyEngine | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:55 | 15 | 3 |
| Producer | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:57 | 12 | 1 |
| SetProducerPauseRequest | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:494 | 2 | 2 |
| SetProducerRateRequest | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:495 | 2 | 2 |
| CreateJarProducerRequest | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:496 | 2 | 2 |
| CreateLiquidProducerRequest | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:497 | 2 | 2 |
| UpdateProducerRequest | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:498 | 2 | 2 |
| SupplyProducerNotFoundException | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:500 | 7 | 3 |
| V3SessionDispatcher | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:11 | 67 | 6 |
| CreateWorkbenchRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:5 | 2 | 2 |
| AttachWorkbenchRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:15 | 2 | 2 |
| AddJarRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:16 | 2 | 2 |
| RemoveJarRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:17 | 2 | 2 |
| TransferJarRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:18 | 2 | 2 |
| AddLiquidRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:19 | 2 | 2 |
| RemoveLiquidRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:20 | 2 | 2 |
| TransferLiquidRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:21 | 2 | 2 |
| OrderLineRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:22 | 3 | 1 |
| OrderRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:23 | 7 | 3 |
| OrderBatchPreviewItem | v3/src/JarSystem.V3.Web/WebApiContracts.cs:24 | 2 | 1 |
| OrderBatchPreviewRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:25 | 2 | 2 |
| AbortExecutionRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:26 | 2 | 2 |
| RunSchedulerRequest | v3/src/JarSystem.V3.Web/WebApiContracts.cs:27 | 2 | 2 |
| OrderRequestMapper | v3/src/JarSystem.V3.Web/WebApiContracts.cs:29 | 1 | 1 |
| SimulationRunnerSnapshot | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:6 | 5 | 1 |
| SimulationRunnerStartRequest | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:15 | 2 | 2 |
| WorldSimulationRunner | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:22 | 8 | 2 |
| ApiPublicSurfaceTests | v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:10 | 1 | 1 |
| CommitContractTests | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:13 | 1 | 1 |
| RecordingObserver | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:433 | 8 | 2 |
| ThrowingObserver | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:448 | 4 | 2 |
| ProbeObserver | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:790 | 17 | 2 |
| CommitParticipantTests | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:12 | 1 | 1 |
| RecordingParticipant | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:16 | 24 | 2 |
| ConstructionEmptySlotTests | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:13 | 1 | 1 |
| CostAccountingTests | v3/tests/JarSystem.V3.Tests/CostAccountingTests.cs:18 | 1 | 1 |
| EmptySlotTests | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:11 | 1 | 1 |
| ExecutionLiquidTransferTests | v3/tests/JarSystem.V3.Tests/ExecutionLiquidTransferTests.cs:10 | 1 | 1 |
| ExecutionSlotTests | v3/tests/JarSystem.V3.Tests/ExecutionSlotTests.cs:10 | 1 | 1 |
| ExecutionStageTests | v3/tests/JarSystem.V3.Tests/ExecutionStageTests.cs:8 | 1 | 1 |
| ExecutionStepTests | v3/tests/JarSystem.V3.Tests/ExecutionStepTests.cs:8 | 1 | 1 |
| ExecutionTests | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:8 | 1 | 1 |
| ThrowingGateParticipant | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:84 | 3 | 1 |
| ThrowingExecutionLockParticipant | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:99 | 5 | 2 |
| ThrowingDeliveryParticipant | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:113 | 3 | 1 |
| ThrowingWorkbenchApplyParticipant | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:134 | 3 | 1 |
| ThrowingQueueResultConsumeParticipant | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:148 | 3 | 1 |
| IntegrationScenarioTests | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:14 | 1 | 1 |
| RecordingObserver | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:224 | 8 | 2 |
| ThrowingObserver | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:233 | 4 | 2 |
| ReentryObserver | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:241 | 2 | 1 |
| RecordingParticipant | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:265 | 24 | 2 |
| JarIdentityTests | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:17 | 1 | 1 |
| LiquidReservationTransferTests | v3/tests/JarSystem.V3.Tests/LiquidReservationTransferTests.cs:8 | 1 | 1 |
| ModelFeasibilityRuleSpaceTests | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:11 | 1 | 1 |
| ModelFeasibilityValidationTests | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:11 | 1 | 1 |
| ModelParityTests | v3/tests/JarSystem.V3.Tests/ModelParityTests.cs:13 | 1 | 1 |
| ModelPlannerTests | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:10 | 1 | 1 |
| MonitorTests | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:11 | 1 | 1 |
| ObservationStreamTests | v3/tests/JarSystem.V3.Tests/ObservationStreamTests.cs:14 | 1 | 1 |
| OrderLibraryTests | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:7 | 1 | 1 |
| OrderStatusTests | v3/tests/JarSystem.V3.Tests/OrderStatusTests.cs:6 | 1 | 1 |
| ReplayDeterminismTests | v3/tests/JarSystem.V3.Tests/ReplayDeterminismTests.cs:14 | 1 | 1 |
| NormalizedState | v3/tests/JarSystem.V3.Tests/ReplayDeterminismTests.cs:168 | 6 | 1 |
| ZoneState | v3/tests/JarSystem.V3.Tests/ReplayDeterminismTests.cs:177 | 3 | 1 |
| ResourceSupplyEngineTests | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:8 | 1 | 1 |
| ResourceZoneBootstrapOptionsTests | v3/tests/JarSystem.V3.Tests/ResourceZoneBootstrapOptionsTests.cs:7 | 1 | 1 |
| SchedulerSlotTests | v3/tests/JarSystem.V3.Tests/SchedulerSlotTests.cs:8 | 1 | 1 |
| ShapeCatalogTests | v3/tests/JarSystem.V3.Tests/ShapeCatalogTests.cs:7 | 1 | 1 |
| SlotFactTests | v3/tests/JarSystem.V3.Tests/SlotFactTests.cs:7 | 1 | 1 |
| SlotModelTests | v3/tests/JarSystem.V3.Tests/SlotModelTests.cs:11 | 1 | 1 |
| SolverPerformanceBaselineTests | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:16 | 1 | 1 |
| TestData | v3/tests/JarSystem.V3.Tests/TestData.cs:5 | 882 | 43 |
| V3ContractBoundaryTests | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:11 | 1 | 1 |
| V3JarIdentityFailureMatrixTests | v3/tests/JarSystem.V3.Tests/V3JarIdentityFailureMatrixTests.cs:9 | 1 | 1 |
| V3PublicApiBoundaryTests | v3/tests/JarSystem.V3.Tests/V3PublicApiBoundaryTests.cs:8 | 1 | 1 |
| V3WorldSessionTests | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:8 | 1 | 1 |
| ThrowingQueueCancellationParticipant | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:19 | 2 | 1 |
| ThrowingExecutionLockParticipant | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:33 | 5 | 2 |
| ThrowingQueueResultConsumedParticipant | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:47 | 2 | 1 |
| WebProjectionTests | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:13 | 1 | 1 |
| ToggleExecutionLockFaultParticipant | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:16 | 2 | 1 |
| WorkbenchAddressingTests | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:7 | 1 | 1 |
| WorkbenchIdentityTests | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:7 | 1 | 1 |
| WorkbenchOperationTests | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:6 | 1 | 1 |
| WorkbenchQueueTests | v3/tests/JarSystem.V3.Tests/WorkbenchQueueTests.cs:8 | 1 | 1 |
| WorkbenchReservationAtomicityTests | v3/tests/JarSystem.V3.Tests/WorkbenchReservationAtomicityTests.cs:7 | 1 | 1 |
| WorkbenchResourceTests | v3/tests/JarSystem.V3.Tests/WorkbenchResourceTests.cs:8 | 1 | 1 |
| WorkbenchRouteIdentityTests | v3/tests/JarSystem.V3.Tests/WorkbenchRouteIdentityTests.cs:11 | 1 | 1 |
| WorkbenchSlotTests | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:7 | 1 | 1 |
| WorldAuthorityTests | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:10 | 1 | 1 |
| ActionCommitObserver | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:490 | 3 | 1 |
| WorldCommitObservationTests | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:8 | 1 | 1 |
| ProbeObserver | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:10 | 17 | 2 |
| ThrowingWantsSnapshotObserver | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:40 | 2 | 1 |
| WorldCommitStreamTests | v3/tests/JarSystem.V3.Tests/WorldCommitStreamTests.cs:6 | 1 | 1 |
| WorldInvariantTests | v3/tests/JarSystem.V3.Tests/WorldInvariantTests.cs:7 | 1 | 1 |
| WorldMonitorTests | v3/tests/JarSystem.V3.Tests/WorldMonitorTests.cs:11 | 1 | 1 |
| WorldMutationBoundaryTests | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:11 | 1 | 1 |
| WorldSchedulerTests | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:9 | 1 | 1 |
| ToggleExecutionBoundFaultParticipant | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:11 | 2 | 1 |
| ToggleQueueCancelledFaultParticipant | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:26 | 2 | 1 |
| ToggleQueueResultConsumedFaultParticipant | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:41 | 2 | 1 |
| ToggleWorkbenchOperationFaultParticipant | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:487 | 3 | 1 |
| WorldSlotCommandTests | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:8 | 1 | 1 |
| WorldTopologyTests | v3/tests/JarSystem.V3.Tests/WorldTopologyTests.cs:6 | 1 | 1 |
| WorldVersionTests | v3/tests/JarSystem.V3.Tests/WorldVersionTests.cs:7 | 1 | 1 |
| ZonePrimitiveTransitionTests | v3/tests/JarSystem.V3.Tests/ZonePrimitiveTransitionTests.cs:7 | 1 | 1 |
| ZoneTransferTests | v3/tests/JarSystem.V3.Tests/ZoneTransferTests.cs:8 | 1 | 1 |

## 方法式声明候选

| Name | Access | Definition | Lexical call-like occurrences | Files | Declaration excerpt |
|---|---|---|---:|---:|---|
| ShapeFor | public | fps-world/ElementJarMapping.cs:30 | 7 | 3 | public static string ShapeFor(ElementKind element) => |
| DisplayName | public | fps-world/ElementJarMapping.cs:35 | 7 | 2 | public static string DisplayName(ElementKind element) => element switch |
| DisplayNameFor | public | fps-world/ElementJarMapping.cs:43 | 6 | 3 | public static string DisplayNameFor(string shape) => |
| Run | private | fps-world/GameSession.cs:69 | 63 | 16 | private void Run(Action action) |
| Reset | public | fps-world/GameSession.cs:103 | 8 | 3 | public void Reset() => Run(() => ResetCore()); |
| ResetCore | private | fps-world/GameSession.cs:105 | 2 | 1 | private void ResetCore() |
| Register | private | fps-world/GameSession.cs:163 | 17 | 5 | private void Register(WorkbenchPresetDefinition preset, V3WorkbenchId? id) |
| Launch | public | fps-world/GameSession.cs:169 | 11 | 3 | public GameStateDto Launch(LoadoutRequest request) => Run(() => LaunchCore(request)); |
| LaunchCore | private | fps-world/GameSession.cs:171 | 2 | 1 | private GameStateDto LaunchCore(LoadoutRequest request) |
| InstanceOf | private | fps-world/GameSession.cs:259 | 3 | 1 | private string InstanceOf(string presetId) => |
| Tick | public | fps-world/GameSession.cs:262 | 28 | 9 | public GameStateDto Tick(int combatKills = 0) => Run(() => TickCore(combatKills)); |
| TickCore | private | fps-world/GameSession.cs:264 | 2 | 1 | private GameStateDto TickCore(int combatKills) |
| StartSkill | public | fps-world/GameSession.cs:301 | 5 | 3 | public StartSkillResult StartSkill(string skillId, double x, double y, double originX, double originY) => |
| StartSkillCore | private | fps-world/GameSession.cs:304 | 2 | 1 | private StartSkillResult StartSkillCore(string skillId, double x, double y, double originX, double originY) |
| DetachWorkbench | public | fps-world/GameSession.cs:365 | 28 | 11 | public WorkbenchChangeResult DetachWorkbench(string slotId) => Run(() => DetachWorkbenchCore(slotId)); |
| DetachWorkbenchCore | private | fps-world/GameSession.cs:367 | 2 | 1 | private WorkbenchChangeResult DetachWorkbenchCore(string slotId) |
| TransferJarToWorkbench | public | fps-world/GameSession.cs:389 | 6 | 3 | public ResourceTransferResult TransferJarToWorkbench(string jarId, string slotId, string expectedType) => |
| TransferJarToWorkbenchCore | private | fps-world/GameSession.cs:392 | 2 | 1 | private ResourceTransferResult TransferJarToWorkbenchCore(string jarId, string slotId, string expectedType) |
| TransferLiquidToWorkbench | public | fps-world/GameSession.cs:423 | 7 | 3 | public ResourceTransferResult TransferLiquidToWorkbench(string slotId, string liquidType) => |
| TransferLiquidToWorkbenchCore | private | fps-world/GameSession.cs:426 | 2 | 1 | private ResourceTransferResult TransferLiquidToWorkbenchCore(string slotId, string liquidType) |
| AttachWorkbench | public | fps-world/GameSession.cs:450 | 41 | 12 | public WorkbenchChangeResult AttachWorkbench(string slotId, string workbenchId) => |
| AttachWorkbenchCore | private | fps-world/GameSession.cs:453 | 2 | 1 | private WorkbenchChangeResult AttachWorkbenchCore(string slotId, string workbenchId) |
| ResolveWorkbenchSlot | private | fps-world/GameSession.cs:482 | 5 | 1 | private static V3Zone? ResolveWorkbenchSlot(string slotId) => slotId switch |
| State | public | fps-world/GameSession.cs:489 | 35 | 3 | public GameStateDto State() => Run(StateUnsafe); |
| GenerateResources | private | fps-world/GameSession.cs:491 | 2 | 1 | private void GenerateResources() |
| TryGetExecution | private | fps-world/GameSession.cs:522 | 23 | 9 | private bool TryGetExecution(V3ExecutionHandle handle, out V3ExecutionSnapshot execution) |
| IsRunning | private | fps-world/GameSession.cs:534 | 3 | 1 | private bool IsRunning(V3ExecutionHandle handle) => |
| ObserveExecution | private | fps-world/GameSession.cs:538 | 2 | 1 | private void ObserveExecution(SkillRuntime slot) |
| ReplaceOrder | private | fps-world/GameSession.cs:601 | 4 | 1 | private void ReplaceOrder(SkillRuntime slot) |
| RefreshMonitors | private | fps-world/GameSession.cs:608 | 6 | 1 | private void RefreshMonitors() |
| ObserveFeasibility | private | fps-world/GameSession.cs:616 | 3 | 1 | private void ObserveFeasibility(SkillRuntime slot) |
| TryCompleteMission | private | fps-world/GameSession.cs:632 | 3 | 1 | private void TryCompleteMission() |
| CreateSkill | private | fps-world/GameSession.cs:649 | 2 | 1 | private SkillRuntime CreateSkill(SkillDefinition definition) => new(definition); |
| StateUnsafe | private | fps-world/GameSession.cs:651 | 25 | 1 | private GameStateDto StateUnsafe() |
| AdvanceActiveEffects | private | fps-world/GameSession.cs:781 | 2 | 1 | private void AdvanceActiveEffects() |
| AddLog | private | fps-world/GameSession.cs:799 | 9 | 1 | private void AddLog(string message) |
| AddEvent | private | fps-world/GameSession.cs:805 | 16 | 1 | private long AddEvent( |
| SkillStateOf | private | fps-world/GameSession.cs:860 | 2 | 1 | private string? SkillStateOf(SkillRuntime slot) => |
| DrainCommits | private | fps-world/GameSession.cs:865 | 10 | 1 | private void DrainCommits() |
| OnCommit | private | fps-world/GameSession.cs:874 | 2 | 1 | private void OnCommit(V3CommitRecord commit) |
| SkillIdForExecution | private | fps-world/GameSession.cs:930 | 2 | 1 | private string? SkillIdForExecution(int? executionId) |
| ToFlowZoneSnapshot | private | fps-world/GameSession.cs:943 | 2 | 1 | private FlowZoneSnapshotDto ToFlowZoneSnapshot( |
| ResourceLiquidTypeSummary | private | fps-world/GameSession.cs:984 | 4 | 1 | private static string ResourceLiquidTypeSummary(V3ZoneSnapshot zone) |
| ResourceLiquidStates | private | fps-world/GameSession.cs:995 | 4 | 1 | private static IReadOnlyList<ResourceLiquidStateDto> ResourceLiquidStates(V3ZoneSnapshot zone) => |
| LiquidLabel | private | fps-world/GameSession.cs:1001 | 7 | 1 | private static string LiquidLabel(V3Liquid liquid) => liquid switch |
| TypeCode | private | fps-world/GameSession.cs:1008 | 3 | 1 | private static string TypeCode(V3JarType type) => $"{type.Shape}/{type.Liquid}"; |
| SlotStateOf | private | fps-world/GameSession.cs:1010 | 3 | 1 | private static string SlotStateOf(V3ZoneSnapshot zone) => zone.WorkbenchId is null ? "Empty" : "Occupied"; |
| ZoneName | private | fps-world/GameSession.cs:1012 | 8 | 1 | private static string ZoneName(V3Zone zone) => zone switch |
| ZoneId | private | fps-world/GameSession.cs:1020 | 2 | 1 | private static string ZoneId(V3Zone zone) => zone switch |
| ZoneOf | private | fps-world/GameSession.cs:1028 | 19 | 3 | private static V3ZoneSnapshot ZoneOf(V3WorldSnapshot snapshot, V3Zone zone) => |
| WorkbenchOf | private | fps-world/GameSession.cs:1031 | 2 | 1 | private static V3WorkbenchSnapshot? WorkbenchOf(V3WorldSnapshot snapshot, V3ZoneSnapshot zone) => |
| AttachDeliveredArtifacts | private | fps-world/GameSession.cs:1034 | 2 | 1 | private void AttachDeliveredArtifacts(int? executionId, IReadOnlyList<V3DeliveredJar>? jars) |
| TrimFlowFrames | private | fps-world/GameSession.cs:1056 | 3 | 1 | private void TrimFlowFrames() |
| Resolve | public | fps-world/LoadoutCatalog.cs:19 | 5 | 3 | public static CharacterDefinition Resolve(string id) => |
| D | private | fps-world/SkillBlueprintCatalog.cs:45 | 29 | 1 | private static SkillDemandLine D(string shape, V3Liquid liquid, int count) => new(shape, liquid, count); |
| Lines | private | fps-world/SkillBlueprintCatalog.cs:47 | 10 | 1 | private static IReadOnlyList<SkillDemandLine> Lines(params SkillDemandLine[] lines) => |
| IsImplemented | public | fps-world/SkillBlueprintCatalog.cs:109 | 2 | 1 | public static bool IsImplemented(string skillId) => Implemented.Contains(skillId); |
| ToOrderRequest | public | fps-world/SkillCatalog.cs:78 | 7 | 3 | public V3OrderRequest ToOrderRequest() |
| Line | private | fps-world/SkillCatalog.cs:99 | 64 | 3 | private static SkillDemandLine Line(string shape, V3Liquid liquid, int count) => |
| Classify | public | fps-world/SkillCatalog.cs:200 | 10 | 4 | public static SkillProfile Classify(IReadOnlyList<SkillDemandLine> lines) |
| Run | public | fps-world/SmokeTest.cs:7 | 63 | 16 | public static void Run() |
| ToDefinition | public | fps-world/WorkbenchCatalog.cs:21 | 5 | 3 | public V3WorkbenchDefinition ToDefinition() => |
| Require | public | fps-world/WorkbenchCatalog.cs:87 | 4 | 3 | public static WorkbenchPresetDefinition Require(string id) => |
| RegisterWorkbench | public | v3/samples/JarSystem.V3.HostSample/HostIdentityRegistry.cs:13 | 6 | 3 | public void RegisterWorkbench(string hostKey, V3WorkbenchId handle) => |
| ResolveWorkbench | public | v3/samples/JarSystem.V3.HostSample/HostIdentityRegistry.cs:16 | 2 | 2 | public V3WorkbenchId ResolveWorkbench(string hostKey) => |
| RegisterJar | public | v3/samples/JarSystem.V3.HostSample/HostIdentityRegistry.cs:19 | 6 | 3 | public void RegisterJar(string hostKey, V3JarId handle) => |
| ResolveJar | public | v3/samples/JarSystem.V3.HostSample/HostIdentityRegistry.cs:22 | 2 | 2 | public V3JarId ResolveJar(string hostKey) => |
| ForgetJar | public | v3/samples/JarSystem.V3.HostSample/HostIdentityRegistry.cs:25 | 1 | 1 | public void ForgetJar(string hostKey) => |
| RegisterExecution | public | v3/samples/JarSystem.V3.HostSample/HostIdentityRegistry.cs:28 | 2 | 2 | public void RegisterExecution(string hostKey, V3ExecutionHandle handle) => |
| ResolveExecution | public | v3/samples/JarSystem.V3.HostSample/HostIdentityRegistry.cs:31 | 2 | 2 | public V3ExecutionHandle ResolveExecution(string hostKey) => |
| Ensure | unknown | v3/samples/JarSystem.V3.HostSample/Program.cs:69 | 5 | 1 | static void Ensure(V3CommandResult result, string operation) |
| New | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:58 | 22 | 11 | public static V3WorldId New() => new(Guid.NewGuid()); |
| ToString | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:59 | 133 | 24 | public override string ToString() => Value.ToString("N"); |
| New | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:64 | 22 | 11 | public static V3WorkbenchId New() => new(Guid.NewGuid()); |
| ToString | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:65 | 133 | 24 | public override string ToString() => Value.ToString("N"); |
| New | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:70 | 22 | 11 | public static V3JarId New() => new(Guid.NewGuid()); |
| ToString | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:71 | 133 | 24 | public override string ToString() => Value.ToString("N"); |
| New | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:76 | 22 | 11 | public static V3ExecutionHandle New() => new(Guid.NewGuid()); |
| ToString | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:77 | 133 | 24 | public override string ToString() => Value.ToString("N"); |
| InZone | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:117 | 99 | 16 | public static V3ResourceAddress InZone(V3Zone zone) => new(zone, null); |
| InWorkbench | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:118 | 26 | 9 | public static V3ResourceAddress InWorkbench(V3WorkbenchId workbench) => new(null, workbench); |
| Success | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:186 | 72 | 16 | public static V3CommandResult Success(Guid? entityId = null) => |
| Reject | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:189 | 154 | 16 | public static V3CommandResult Reject( |
| Create | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:203 | 175 | 37 | public static CommitEnvelope Create( |
| AppendFacts | private | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:216 | 2 | 1 | private void AppendFacts(IReadOnlyList<ICommitFact> facts) |
| ExpandGate | public | v3/src/JarSystem.V3.Core/Domain/CommitExpanders.cs:13 | 4 | 4 | public static ExpansionOutcome ExpandGate( |
| New | public | v3/src/JarSystem.V3.Core/Domain/CommitIdentity.cs:9 | 22 | 11 | public static WorldIncarnationId New() => new(Guid.NewGuid()); |
| ToString | public | v3/src/JarSystem.V3.Core/Domain/CommitIdentity.cs:11 | 133 | 24 | public override string ToString() => Value.ToString("N"); |
| ToString | public | v3/src/JarSystem.V3.Core/Domain/CommitIdentity.cs:20 | 133 | 24 | public override string ToString() => Value.ToString(); |
| Accepted | public | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:126 | 2 | 2 | public static ExpansionOutcome Accepted(ExpansionResult result) |
| Rejected | public | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:132 | 18 | 4 | public static ExpansionOutcome Rejected(WorldCommandResult rejection) |
| Register | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:83 | 17 | 5 | public void Register(BusinessIntent intent) |
| Freeze | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:103 | 9 | 3 | public void Freeze() => Advance(LedgerPhase.Describing, LedgerPhase.Frozen); |
| SetPlannedExecutionId | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:106 | 2 | 2 | public void SetPlannedExecutionId(int executionId) |
| AddExpansion | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:119 | 6 | 3 | public void AddExpansion(ExpansionResult expansion) |
| MarkChecked | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:130 | 7 | 3 | public void MarkChecked() => Advance(LedgerPhase.Frozen, LedgerPhase.Checked); |
| MarkApplying | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:132 | 7 | 3 | public void MarkApplying() => Advance(LedgerPhase.Checked, LedgerPhase.Applying); |
| MarkPrimitiveApplied | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:135 | 5 | 3 | public void MarkPrimitiveApplied() |
| AddFactDraft | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:142 | 6 | 2 | public void AddFactDraft(FactDraft draft) |
| MarkApplied | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:149 | 6 | 3 | public void MarkApplied() => Advance(LedgerPhase.Applying, LedgerPhase.Applied); |
| Reject | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:152 | 154 | 16 | public void Reject(WorldCommandResult rejection) |
| TryFault | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:165 | 2 | 2 | public bool TryFault(long faultRecordId) |
| Advance | private | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:178 | 5 | 1 | private void Advance(LedgerPhase from, LedgerPhase to) |
| RequirePhase | private | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:188 | 6 | 1 | private void RequirePhase(LedgerPhase expected, string message) |
| ToString | public | v3/src/JarSystem.V3.Core/Domain/Jar.cs:30 | 133 | 24 | public override string ToString() => IsOccupied ? $"{Type}#{Id}#exec{ExecutionId}" : $"{Type}#{Id}"; |
| New | public | v3/src/JarSystem.V3.Core/Domain/JarId.cs:20 | 22 | 11 | public static JarId New() => new(Guid.NewGuid()); |
| ToString | public | v3/src/JarSystem.V3.Core/Domain/JarId.cs:22 | 133 | 24 | public override string ToString() => Value.ToString("N"); |
| Deconstruct | public | v3/src/JarSystem.V3.Core/Domain/JarType.cs:27 | 1 | 1 | public void Deconstruct(out ShapeId shape, out LiquidMark liquid) |
| ToString | public | v3/src/JarSystem.V3.Core/Domain/JarType.cs:33 | 133 | 24 | public override string ToString() => $"{TypeId}/{Liquid}"; |
| ShapeId | public | v3/src/JarSystem.V3.Core/Domain/JarTypeId.cs:21 | 63 | 12 | public static implicit operator ShapeId(JarTypeId typeId) => |
| ToString | public | v3/src/JarSystem.V3.Core/Domain/JarTypeId.cs:24 | 133 | 24 | public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture); |
| ToString | public | v3/src/JarSystem.V3.Core/Domain/ShapeId.cs:56 | 133 | 24 | public override string ToString() => Value; |
| AddJar | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:165 | 373 | 56 | internal void AddJar(Jar jar) |
| RemoveJar | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:176 | 28 | 14 | internal bool RemoveJar(Jar jar) |
| RemoveJars | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:181 | 2 | 2 | internal int RemoveJars(IReadOnlySet<Jar> jars) |
| Contains | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:187 | 318 | 55 | public bool Contains(Jar jar) |
| EnabledOps | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:194 | 8 | 4 | public IReadOnlyList<WorkbenchOperation> EnabledOps(Jar jar) |
| RequiredLiquidFor | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:225 | 2 | 2 | internal int RequiredLiquidFor(Jar jar, WorkbenchOperation operation) => operation.Kind switch |
| TryApply | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:232 | 21 | 5 | internal bool TryApply(Jar jar, WorkbenchOperation operation, out string? error, bool notify = true) |
| CanAcceptLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:282 | 8 | 4 | internal bool CanAcceptLiquid(LiquidMark type, int count) => |
| TryAddLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:289 | 85 | 20 | internal bool TryAddLiquid(LiquidMark type, int count, bool notify = true) |
| RemoveLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:301 | 22 | 12 | internal int RemoveLiquid(int count, bool notify = true) |
| CanProduce | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:314 | 3 | 3 | public bool CanProduce(JarType target, JarType source, out int liquidCost) |
| IsMainTypeId | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:341 | 9 | 2 | private bool IsMainTypeId(JarTypeId typeId) => _mainSet.Contains(typeId); |
| CanReshape | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:343 | 2 | 1 | private bool CanReshape(Jar jar, out IReadOnlyList<JarTypeId> targets) |
| ReservedLiquidCountFor | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:387 | 58 | 9 | internal int ReservedLiquidCountFor(int executionId) |
| LiquidReservationSnapshot | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:393 | 10 | 6 | internal IReadOnlyDictionary<int, int> LiquidReservationSnapshot() => |
| ReleaseAllLiquidReservations | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:396 | 9 | 7 | internal int ReleaseAllLiquidReservations(int executionId) |
| TryReserveLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:402 | 30 | 17 | internal bool TryReserveLiquid(LiquidMark type, int count, int executionId) |
| ConsumeReservedLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:412 | 7 | 2 | internal void ConsumeReservedLiquid(int executionId, int count) |
| AddReservedLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:421 | 7 | 3 | internal void AddReservedLiquid(int executionId, int count) |
| New | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchId.cs:14 | 22 | 11 | public static WorkbenchId New() => new(Guid.NewGuid()); |
| ToString | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchId.cs:16 | 133 | 24 | public override string ToString() => Value.ToString("N"); |
| Fill | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperation.cs:32 | 48 | 14 | public static WorkbenchOperation Fill() => new(WorkbenchOperationKind.Fill); |
| Drain | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperation.cs:34 | 9 | 5 | public static WorkbenchOperation Drain() => new(WorkbenchOperationKind.Drain); |
| Reshape | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperation.cs:36 | 17 | 6 | public static WorkbenchOperation Reshape(JarTypeId target) => |
| Reshape | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperation.cs:39 | 17 | 6 | public static WorkbenchOperation Reshape(ShapeId target) => |
| ToString | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperation.cs:42 | 133 | 24 | public override string ToString() => Kind == WorkbenchOperationKind.Reshape |
| ToString | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:8 | 133 | 24 | public override string ToString() => $"e#{ExecutionId} {Operation} {Jar.Type}"; |
| Empty | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:22 | 101 | 34 | public static WorkbenchHeadResult Empty() => new(false, false, null, null, null, null); |
| Rejected | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:24 | 18 | 4 | public static WorkbenchHeadResult Rejected(WorkbenchQueueEntry entry, string reason) => |
| Applied | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:27 | 3 | 2 | public static WorkbenchHeadResult Applied( |
| Rejected | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:44 | 18 | 4 | public static WorkbenchOperationCheck Rejected(string reason) => |
| Ok | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:47 | 28 | 4 | public static WorkbenchOperationCheck Ok(int reservedLiquidConsumed) => |
| Bump | private | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:85 | 13 | 2 | private void Bump() |
| HasPendingResultForExecution | internal | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:104 | 6 | 5 | internal bool HasPendingResultForExecution(int executionId) => |
| PendingResultCountForExecution | internal | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:107 | 14 | 4 | internal int PendingResultCountForExecution(int executionId) => |
| Enqueue | internal | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:115 | 39 | 14 | internal int Enqueue(int executionId, WorkbenchOperation operation, Jar jar) |
| TryExecuteHead | internal | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:126 | 26 | 12 | internal WorkbenchHeadResult TryExecuteHead(WorldTransitionScope? scope = null) |
| TryPeekResult | internal | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:228 | 2 | 2 | internal bool TryPeekResult(int executionId, Jar jar, out WorkbenchHeadResult? result) |
| TryTakeResult | internal | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:234 | 3 | 3 | internal bool TryTakeResult(int executionId, Jar jar, out WorkbenchHeadResult? result) |
| CancelExecutionDetailed | internal | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:253 | 3 | 2 | internal WorkbenchQueueCancellation CancelExecutionDetailed(int executionId) |
| CancelExecution | internal | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:294 | 5 | 3 | internal IReadOnlyList<WorkbenchQueueEntry> CancelExecution(int executionId) => |
| Accept | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchSlot.cs:38 | 15 | 2 | public static SlotCheck Accept() => new(true, SlotRejectionCode.None, null); |
| Reject | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchSlot.cs:40 | 154 | 16 | public static SlotCheck Reject(SlotRejectionCode code, string reason) => |
| FromZone | public | v3/src/JarSystem.V3.Core/Domain/World.cs:11 | 8 | 4 | public static ResourceRef FromZone(Zone zone) => new(zone, null); |
| FromWorkbench | public | v3/src/JarSystem.V3.Core/Domain/World.cs:13 | 14 | 4 | public static ResourceRef FromWorkbench(WorkbenchId workbenchId) => new(null, workbenchId); |
| RegisterKnownWorkbench | private | v3/src/JarSystem.V3.Core/Domain/World.cs:100 | 3 | 1 | private void RegisterKnownWorkbench(Workbench? workbench) |
| WireQueue | private | v3/src/JarSystem.V3.Core/Domain/World.cs:116 | 4 | 1 | private void WireQueue(WorkbenchOperationQueue? queue) |
| OnQueueChanged | private | v3/src/JarSystem.V3.Core/Domain/World.cs:126 | 2 | 1 | private void OnQueueChanged(WorkbenchOperationQueue queue) |
| QueueName | private | v3/src/JarSystem.V3.Core/Domain/World.cs:132 | 3 | 1 | private string QueueName(WorkbenchOperationQueue queue) => |
| QueueWorkbenchId | private | v3/src/JarSystem.V3.Core/Domain/World.cs:137 | 3 | 1 | private WorkbenchId? QueueWorkbenchId(WorkbenchOperationQueue queue) |
| TryGetWorkbench | public | v3/src/JarSystem.V3.Core/Domain/World.cs:221 | 4 | 2 | public bool TryGetWorkbench(WorkbenchId id, out Workbench? workbench) => |
| TryGetWorkbenchZone | public | v3/src/JarSystem.V3.Core/Domain/World.cs:225 | 13 | 4 | public bool TryGetWorkbenchZone(WorkbenchId id, out Zone? zone) |
| Seal | public | v3/src/JarSystem.V3.Core/Domain/World.cs:250 | 52 | 19 | public WorldCommandResult Seal() => RunTransition(TransitionKind.Seal, null, _ => |
| BootstrapAddJar | public | v3/src/JarSystem.V3.Core/Domain/World.cs:270 | 17 | 8 | public WorldCommandResult BootstrapAddJar(Zone zone, Jar jar) |
| BootstrapAddLiquid | public | v3/src/JarSystem.V3.Core/Domain/World.cs:278 | 6 | 5 | public WorldCommandResult BootstrapAddLiquid(Zone zone, LiquidMark type, int count) |
| TryAddJar | public | v3/src/JarSystem.V3.Core/Domain/World.cs:289 | 38 | 12 | public WorldCommandResult TryAddJar(Zone zone, Jar jar) |
| TryRemoveJar | public | v3/src/JarSystem.V3.Core/Domain/World.cs:296 | 4 | 4 | public WorldCommandResult TryRemoveJar(Zone zone, Jar jar) |
| RemoveJar | private | v3/src/JarSystem.V3.Core/Domain/World.cs:303 | 28 | 14 | private WorldCommandResult RemoveJar(Zone zone, Jar jar, WorldTransitionScope? scope = null) |
| TryAddLiquid | public | v3/src/JarSystem.V3.Core/Domain/World.cs:325 | 85 | 20 | public WorldCommandResult TryAddLiquid(Zone zone, LiquidMark type, int count) |
| TryRemoveLiquid | public | v3/src/JarSystem.V3.Core/Domain/World.cs:331 | 6 | 5 | public WorldCommandResult TryRemoveLiquid(Zone zone, int count) |
| TryRemoveLiquid | public | v3/src/JarSystem.V3.Core/Domain/World.cs:337 | 6 | 5 | public WorldCommandResult TryRemoveLiquid(Zone zone, LiquidMark type, int count) |
| RemoveLiquid | private | v3/src/JarSystem.V3.Core/Domain/World.cs:343 | 22 | 12 | private WorldCommandResult RemoveLiquid(Zone zone, int count, WorldTransitionScope? scope = null) |
| RemoveLiquid | private | v3/src/JarSystem.V3.Core/Domain/World.cs:372 | 22 | 12 | private WorldCommandResult RemoveLiquid(Zone zone, LiquidMark type, int count, WorldTransitionScope? scope = null) |
| TryTransferJar | public | v3/src/JarSystem.V3.Core/Domain/World.cs:383 | 12 | 7 | public WorldCommandResult TryTransferJar(Zone source, Zone target, Jar jar) |
| TransferJar | private | v3/src/JarSystem.V3.Core/Domain/World.cs:391 | 24 | 11 | private WorldCommandResult TransferJar(Zone source, Zone target, Jar jar, WorldTransitionScope? scope = null) |
| TryTransferLiquid | public | v3/src/JarSystem.V3.Core/Domain/World.cs:423 | 7 | 5 | public WorldCommandResult TryTransferLiquid(Zone source, Zone target, LiquidMark type) |
| TransferLiquid | private | v3/src/JarSystem.V3.Core/Domain/World.cs:430 | 12 | 8 | private WorldCommandResult TransferLiquid(Zone source, Zone target, LiquidMark type, WorldTransitionScope? scope = null) |
| TryTransferJar | public | v3/src/JarSystem.V3.Core/Domain/World.cs:458 | 12 | 7 | public WorldCommandResult TryTransferJar(ResourceRef source, ResourceRef target, Jar jar) |
| TryTransferLiquid | public | v3/src/JarSystem.V3.Core/Domain/World.cs:478 | 7 | 5 | public WorldCommandResult TryTransferLiquid(ResourceRef source, ResourceRef target, LiquidMark type) => |
| TryAddJarToWorkbench | public | v3/src/JarSystem.V3.Core/Domain/World.cs:495 | 3 | 2 | public WorldCommandResult TryAddJarToWorkbench(WorkbenchId id, Jar jar) |
| TryRemoveJarFromWorkbench | public | v3/src/JarSystem.V3.Core/Domain/World.cs:504 | 2 | 2 | public WorldCommandResult TryRemoveJarFromWorkbench(WorkbenchId id, Jar jar) |
| TryAddLiquidToWorkbench | public | v3/src/JarSystem.V3.Core/Domain/World.cs:513 | 1 | 1 | public WorldCommandResult TryAddLiquidToWorkbench(WorkbenchId id, LiquidMark type, int count) => |
| TryRemoveLiquidFromWorkbench | public | v3/src/JarSystem.V3.Core/Domain/World.cs:519 | 1 | 1 | public WorldCommandResult TryRemoveLiquidFromWorkbench(WorkbenchId id, int count) => |
| TryResolveResourceRef | private | v3/src/JarSystem.V3.Core/Domain/World.cs:524 | 9 | 1 | private bool TryResolveResourceRef(ResourceRef reference, out Zone zone, out WorldCommandResult error) |
| TryAttachWorkbench | public | v3/src/JarSystem.V3.Core/Domain/World.cs:558 | 38 | 10 | public WorldCommandResult TryAttachWorkbench(Zone slot, Workbench workbench) |
| TryDetachWorkbench | public | v3/src/JarSystem.V3.Core/Domain/World.cs:577 | 42 | 14 | public WorldCommandResult TryDetachWorkbench(Zone slot) |
| EnterObserver | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:592 | 3 | 2 | internal void EnterObserver() => _observerDepth++; |
| ExitObserver | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:594 | 3 | 2 | internal void ExitObserver() |
| ObserveCommits | public | v3/src/JarSystem.V3.Core/Domain/World.cs:606 | 5 | 3 | public IDisposable ObserveCommits(Action<WorldCommitRecord> observer) |
| RegisterCommitObserver | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:618 | 27 | 5 | internal void RegisterCommitObserver(IWorldCommitObserver observer) |
| RegisterCommitParticipant | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:637 | 38 | 7 | internal void RegisterCommitParticipant(ICommitParticipant participant) |
| UnregisterCommitObserver | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:671 | 5 | 3 | internal bool UnregisterCommitObserver(IWorldCommitObserver observer) |
| CreateCommitObservationDiagnostics | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:694 | 2 | 1 | internal CommitObservationDiagnostics CreateCommitObservationDiagnostics() => new( |
| AddBoundedError | private | v3/src/JarSystem.V3.Core/Domain/World.cs:700 | 4 | 1 | private static void AddBoundedError(List<string> errors, string message) |
| CaptureResourceSnapshot | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:720 | 6 | 4 | internal WorldResourceSnapshot CaptureResourceSnapshot() |
| NotifyCommitted | private | v3/src/JarSystem.V3.Core/Domain/World.cs:802 | 2 | 1 | private void NotifyCommitted( |
| OnCommitted | public | v3/src/JarSystem.V3.Core/Domain/World.cs:913 | 13 | 7 | public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) |
| Dispose | public | v3/src/JarSystem.V3.Core/Domain/World.cs:942 | 15 | 8 | public void Dispose() |
| GuardNotObserving | private | v3/src/JarSystem.V3.Core/Domain/World.cs:949 | 3 | 1 | private void GuardNotObserving(string operation) |
| ZoneIndexOf | private | v3/src/JarSystem.V3.Core/Domain/World.cs:957 | 4 | 1 | private int ZoneIndexOf(Zone zone) => |
| SlotClosed | private | v3/src/JarSystem.V3.Core/Domain/World.cs:962 | 10 | 1 | private static WorldCommandResult? SlotClosed(Zone zone) => |
| AddJar | private | v3/src/JarSystem.V3.Core/Domain/World.cs:970 | 373 | 56 | private WorldCommandResult AddJar(Zone zone, Jar jar, bool bootstrap, WorldTransitionScope? scope = null) |
| AddLiquid | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1014 | 34 | 15 | private WorldCommandResult AddLiquid(Zone zone, LiquidMark type, int count, bool bootstrap, WorldTransitionScope? scope = null) |
| IsWorkbenchSlot | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1056 | 3 | 1 | private bool IsWorkbenchSlot(Zone slot) => |
| AttachWorkbench | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1059 | 41 | 12 | private WorldCommandResult AttachWorkbench(Zone slot, Workbench workbench, WorldTransitionScope scope) |
| DetachWorkbench | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1115 | 28 | 11 | private WorldCommandResult DetachWorkbench(Zone slot, WorldTransitionScope scope) |
| ToCommandRejection | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1173 | 5 | 1 | private static WorldCommandRejection ToCommandRejection(SlotRejectionCode code) => code switch |
| UnwireQueue | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1184 | 2 | 1 | private static void UnwireQueue(WorkbenchOperationQueue queue) => queue.Changed = null; |
| RegisterExecutionDependency | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:1186 | 2 | 2 | internal void RegisterExecutionDependency(int executionId, IEnumerable<Zone> zones) |
| UnregisterExecutionDependency | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:1192 | 3 | 2 | internal void UnregisterExecutionDependency(int executionId) => |
| HasActiveExecutionDependingOn | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1195 | 2 | 1 | private bool HasActiveExecutionDependingOn(Zone slot) => |
| RunTransition | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:1202 | 66 | 12 | internal WorldCommandResult RunTransition( |
| DefaultLogicalActionId | unknown | v3/src/JarSystem.V3.Core/Domain/World.cs:1238 | 3 | 1 | new IntentLedger(IncarnationId, kind, logicalActionId ?? DefaultLogicalActionId(kind))); |
| DefaultLogicalActionId | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1429 | 3 | 1 | private static string DefaultLogicalActionId(TransitionKind kind) => |
| RecordFault | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1432 | 8 | 1 | private WorldCommandResult RecordFault( |
| ApplyWorkbenchOperation | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:1471 | 2 | 2 | internal WorkbenchHeadResult ApplyWorkbenchOperation( |
| ExecuteWorkbenchQueueHead | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:1482 | 3 | 3 | internal WorkbenchHeadResult ExecuteWorkbenchQueueHead(Zone zone, WorldTransitionScope scope) |
| Publish | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1489 | 19 | 2 | private void Publish(WorldTransitionScope scope) |
| Record | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1501 | 19 | 2 | private WorldCommandResult Record(WorldCommandResult result) |
| ValidateForSeal | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1507 | 2 | 1 | private List<string> ValidateForSeal() |
| AnyZoneContains | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1576 | 2 | 1 | private bool AnyZoneContains(Jar jar) => |
| AnyZoneHoldsJarId | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1584 | 2 | 1 | private bool AnyZoneHoldsJarId(Jar jar) => |
| ZoneHoldsJarId | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1588 | 5 | 1 | private static bool ZoneHoldsJarId(Zone zone, Jar jar) |
| Owns | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1601 | 13 | 1 | private bool Owns(Zone zone) => |
| RouteFor | public | v3/src/JarSystem.V3.Core/Domain/World.cs:1615 | 7 | 5 | public IReadOnlyList<Zone> RouteFor(OrderType type) => type switch |
| ZoneVersion | public | v3/src/JarSystem.V3.Core/Domain/World.cs:1629 | 29 | 7 | public int ZoneVersion(Zone zone) => _zoneVersions.GetValueOrDefault(zone); |
| RouteVersion | public | v3/src/JarSystem.V3.Core/Domain/World.cs:1635 | 12 | 2 | public int RouteVersion(OrderType type) |
| Touch | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:1647 | 3 | 3 | internal void Touch(Zone zone) |
| Wire | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1653 | 5 | 1 | private void Wire(Zone zone) => zone.Changed = () => Bump(zone); |
| Bump | private | v3/src/JarSystem.V3.Core/Domain/World.cs:1655 | 13 | 2 | private void Bump(Zone zone) |
| PeekNextExecutionId | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:1662 | 8 | 3 | internal int PeekNextExecutionId() => _executionCounter + 1; |
| CommitExecutionId | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:1665 | 3 | 2 | internal void CommitExecutionId(int executionId) |
| ZoneOf | public | v3/src/JarSystem.V3.Core/Domain/World.cs:1678 | 19 | 3 | public Zone ZoneOf(Jar jar) |
| Success | public | v3/src/JarSystem.V3.Core/Domain/WorldCommandResult.cs:30 | 72 | 16 | public static WorldCommandResult Success() => new(true, WorldCommandRejection.None, null); |
| Reject | public | v3/src/JarSystem.V3.Core/Domain/WorldCommandResult.cs:32 | 154 | 16 | public static WorldCommandResult Reject( |
| bool | public | v3/src/JarSystem.V3.Core/Domain/WorldCommandResult.cs:45 | 1 | 1 | public static implicit operator bool(WorldCommandResult result) => result.Accepted; |
| MarkQueueChanged | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:86 | 4 | 3 | public void MarkQueueChanged(WorkbenchOperationQueue queue) |
| AddFact | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:100 | 35 | 9 | public void AddFact(ICommitFact fact) |
| AssignExecutionId | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:108 | 4 | 3 | public void AssignExecutionId(int executionId) |
| MarkChanged | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:117 | 12 | 6 | public void MarkChanged(Zone zone) |
| Commit | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:131 | 4 | 4 | public void Commit() => IsCommitted = true; |
| Accept | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:8 | 15 | 2 | public static ZoneCheck Accept() => new(true, null); |
| Reject | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:10 | 154 | 16 | public static ZoneCheck Reject(string reason) => new(false, reason); |
| Accept | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:19 | 15 | 2 | public static ReservedLiquidCheck Accept(bool consumesReservation) => |
| Reject | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:22 | 154 | 16 | public static ReservedLiquidCheck Reject(string reason) => new(false, reason, false); |
| NotifyChanged | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:44 | 3 | 2 | internal void NotifyChanged() => Changed?.Invoke(); |
| Publish | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:47 | 19 | 2 | private void Publish(WorldTransitionScope? scope) |
| CheckAttach | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:127 | 4 | 3 | internal SlotCheck CheckAttach(Workbench? workbench) |
| AttachWorkbench | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:146 | 41 | 12 | internal SlotCheck AttachWorkbench(Workbench workbench, WorldTransitionScope? scope = null) |
| CheckDetach | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:156 | 3 | 2 | internal SlotCheck CheckDetach() |
| DetachWorkbench | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:175 | 28 | 11 | internal SlotCheck DetachWorkbench(WorldTransitionScope? scope = null) |
| Bind | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:184 | 3 | 1 | private void Bind(Workbench workbench) |
| Unbind | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:192 | 2 | 1 | private void Unbind() |
| LiquidCount | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:224 | 40 | 7 | public int LiquidCount(LiquidMark type) => Workbench is not null |
| ReservedLiquidCountForType | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:228 | 5 | 4 | public int ReservedLiquidCountForType(LiquidMark type) => Workbench is not null |
| ReservedLiquidCountFor | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:232 | 58 | 9 | public int ReservedLiquidCountFor(int executionId, LiquidMark type) |
| AvailableLiquidCountFor | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:239 | 24 | 10 | public int AvailableLiquidCountFor(LiquidMark type) => |
| ReservedLiquidCountFor | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:248 | 58 | 9 | internal int ReservedLiquidCountFor(int executionId) |
| LiquidReservationSnapshot | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:256 | 10 | 6 | public IReadOnlyDictionary<int, int> LiquidReservationSnapshot() => |
| LiquidReservationDetailsSnapshot | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:261 | 4 | 3 | internal IReadOnlyDictionary<(int ExecutionId, LiquidMark Type), int> LiquidReservationDetailsSnapshot() => |
| ReleaseAllLiquidReservations | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:268 | 9 | 7 | internal int ReleaseAllLiquidReservations(int executionId, WorldTransitionScope? scope = null) |
| TryReserveLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:300 | 30 | 17 | internal bool TryReserveLiquid( |
| ConsumeReservedLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:327 | 7 | 2 | internal void ConsumeReservedLiquid(int executionId, int count) => |
| ConsumeReservedLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:330 | 7 | 2 | internal void ConsumeReservedLiquid(int executionId, LiquidMark type, int count) |
| AddReservedLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:344 | 7 | 3 | internal void AddReservedLiquid(int executionId, int count) => |
| AddReservedLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:347 | 7 | 3 | internal void AddReservedLiquid(int executionId, LiquidMark type, int count) |
| CheckWorkbenchOperation | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:363 | 5 | 3 | internal WorkbenchOperationCheck CheckWorkbenchOperation(WorkbenchQueueEntry entry) |
| ApplyCheckedWorkbenchOperation | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:390 | 4 | 3 | internal WorkbenchHeadResult ApplyCheckedWorkbenchOperation( |
| TryApplyWorkbenchOperation | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:433 | 2 | 2 | internal WorkbenchHeadResult TryApplyWorkbenchOperation( |
| CheckAddJar | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:445 | 3 | 2 | internal ZoneCheck CheckAddJar(Jar jar) |
| ApplyAddJar | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:456 | 2 | 1 | internal void ApplyAddJar(Jar jar, WorldTransitionScope? scope = null) |
| AddJar | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:464 | 373 | 56 | internal void AddJar(Jar jar, WorldTransitionScope? scope = null) |
| AddJarCore | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:471 | 3 | 1 | private void AddJarCore(Jar jar) |
| RemoveJarCore | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:479 | 4 | 1 | private bool RemoveJarCore(Jar jar) => |
| CanAcceptJar | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:485 | 6 | 3 | public bool CanAcceptJar(Jar jar) |
| CanAcceptLiquid | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:498 | 8 | 4 | public bool CanAcceptLiquid(LiquidMark type) |
| CheckTransferJarTo | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:517 | 5 | 4 | internal ZoneCheck CheckTransferJarTo(Zone target, Jar jar, int? executionId = null) |
| ApplyTransferJarTo | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:535 | 4 | 3 | internal bool ApplyTransferJarTo(Zone target, Jar jar, WorldTransitionScope? scope = null) |
| TryTransferJarTo | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:552 | 8 | 3 | internal bool TryTransferJarTo( |
| CheckTransferLiquidTo | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:563 | 3 | 2 | internal ZoneCheck CheckTransferLiquidTo(Zone target, LiquidMark type) |
| ApplyTransferLiquidTo | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:585 | 3 | 2 | internal bool ApplyTransferLiquidTo( |
| TryTransferLiquidTo | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:605 | 11 | 3 | internal bool TryTransferLiquidTo( |
| CheckTransferReservedLiquidTo | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:615 | 9 | 4 | internal ReservedLiquidCheck CheckTransferReservedLiquidTo( |
| ApplyTransferReservedLiquidTo | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:642 | 6 | 3 | internal bool ApplyTransferReservedLiquidTo( |
| TryTransferReservedLiquidTo | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:672 | 3 | 2 | internal bool TryTransferReservedLiquidTo( |
| TryAddLiquidCore | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:685 | 4 | 1 | private bool TryAddLiquidCore(LiquidMark type, int count) |
| RemoveLiquidCore | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:694 | 7 | 1 | private int RemoveLiquidCore(LiquidMark type, int count) |
| RemoveLiquidCore | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:708 | 7 | 1 | private int RemoveLiquidCore(int count) |
| CheckRemoveJar | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:716 | 2 | 1 | internal ZoneCheck CheckRemoveJar(Jar jar, int? executionId = null) |
| ApplyRemoveJar | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:730 | 2 | 1 | internal void ApplyRemoveJar(Jar jar, WorldTransitionScope? scope = null) |
| RemoveJar | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:737 | 28 | 14 | internal bool RemoveJar(Jar jar, int? executionId = null, WorldTransitionScope? scope = null) |
| CheckDeliverJars | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:754 | 4 | 3 | internal ZoneCheck CheckDeliverJars(IReadOnlyList<Jar> jars, int executionId) |
| ApplyDeliverJars | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:774 | 3 | 2 | internal bool ApplyDeliverJars( |
| TryDeliverJars | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:798 | 3 | 2 | internal bool TryDeliverJars( |
| CheckAddLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:808 | 3 | 1 | internal ZoneCheck CheckAddLiquid(LiquidMark type, int count) |
| ApplyAddLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:836 | 2 | 1 | internal void ApplyAddLiquid(LiquidMark type, int count, WorldTransitionScope? scope = null) |
| TryAddLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:856 | 85 | 20 | internal bool TryAddLiquid(LiquidMark type, int count, WorldTransitionScope? scope = null) |
| CheckRemoveLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:865 | 3 | 2 | internal ZoneCheck CheckRemoveLiquid(int count) |
| CheckRemoveLiquidOfType | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:874 | 3 | 1 | internal ZoneCheck CheckRemoveLiquidOfType(LiquidMark type, int count) |
| ApplyRemoveLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:884 | 2 | 1 | internal int ApplyRemoveLiquid(int count, WorldTransitionScope? scope = null) |
| ApplyRemoveLiquidOfType | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:892 | 3 | 1 | internal int ApplyRemoveLiquidOfType(LiquidMark type, int count, WorldTransitionScope? scope = null) |
| RemoveLiquid | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:901 | 22 | 12 | internal int RemoveLiquid(int count, WorldTransitionScope? scope = null) => ApplyRemoveLiquid(count, scope); |
| RemoveLiquidOfType | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:903 | 3 | 3 | internal int RemoveLiquidOfType(LiquidMark type, int count, WorldTransitionScope? scope = null) => ApplyRemoveLiquidOfType(type, count, scope); |
| Create | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:178 | 175 | 37 | public static Execution Create(World world, OrderDemand order, Action<ExecutionEvent>? onEvent = null) |
| CreateFromPath | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:189 | 6 | 4 | public static Execution CreateFromPath( |
| PrepareForStart | internal | v3/src/JarSystem.V3.Core/Solving/Execution.cs:206 | 4 | 2 | internal static Execution PrepareForStart( |
| Run | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:320 | 63 | 16 | public ExecutionState Run() |
| TryExecuteOwnHead | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:345 | 2 | 1 | private bool TryExecuteOwnHead() |
| Step | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:392 | 54 | 9 | public bool Step() |
| StepGate | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:458 | 2 | 1 | private bool StepGate(GateAction gate) |
| Apply | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:479 | 26 | 10 | public bool Apply(Jar source, WorkbenchOperation operation, JarType target) |
| Abort | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:565 | 26 | 16 | public ExecutionState Abort(string reason) => |
| Finish | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:572 | 7 | 1 | private ExecutionState Finish( |
| CancelQueuedOperations | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:633 | 3 | 1 | private List<QueueCancellation> CancelQueuedOperations() |
| EvaluateCurrentStage | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:677 | 2 | 2 | public StageCheckResult EvaluateCurrentStage() |
| EvaluateStage | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:687 | 3 | 1 | private StageCheckResult EvaluateStage(int index) |
| Lock | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:730 | 3 | 1 | private void Lock() |
| BuildLockExpansion | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:830 | 2 | 1 | private ExpansionResult BuildLockExpansion(int executionId) |
| PlanLockInitialJars | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:852 | 2 | 1 | private void PlanLockInitialJars() |
| PlanLiquidReservations | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:892 | 2 | 1 | private void PlanLiquidReservations() |
| CaptureAndReleaseLiquidReservations | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:948 | 2 | 1 | private void CaptureAndReleaseLiquidReservations(WorldTransitionScope? scope = null) |
| LinkOperationTargets | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:961 | 2 | 1 | private void LinkOperationTargets() |
| GateTransfer | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:992 | 2 | 1 | private bool GateTransfer(GateAction gate) |
| EmitGate | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1259 | 3 | 1 | private void EmitGate( |
| StepOperation | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1305 | 3 | 1 | private bool StepOperation(WorkbenchAction operation) |
| BuildOperation | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1579 | 2 | 1 | private static WorkbenchOperation BuildOperation(WorkbenchAction operation) => operation.Kind switch |
| Deliver | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1587 | 4 | 2 | private ExecutionState Deliver() |
| DemandMatches | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1762 | 2 | 1 | private bool DemandMatches(IReadOnlyList<Jar> delivered) |
| ToQueueResultProduction | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1786 | 5 | 1 | private static QueueResultProduction? ToQueueResultProduction(WorkbenchHeadResult? result) |
| ToQueueResultConsumption | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1796 | 4 | 1 | private static QueueResultConsumption? ToQueueResultConsumption(WorkbenchHeadResult? result, long? commitId = null) |
| BuildWorkbenchJarChanges | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1802 | 4 | 1 | private static IReadOnlyList<JarChange>? BuildWorkbenchJarChanges( |
| BuildWorkbenchReservationChanges | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1823 | 4 | 1 | private static IReadOnlyList<LiquidReservationChange>? BuildWorkbenchReservationChanges( |
| FailAfterFault | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1848 | 7 | 1 | private bool FailAfterFault( |
| RecordCommitFault | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1864 | 3 | 1 | private void RecordCommitFault( |
| ReleaseLocked | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1902 | 3 | 1 | private void ReleaseLocked(WorldTransitionScope? scope = null) |
| MarkLockedZones | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1927 | 3 | 1 | private void MarkLockedZones(WorldTransitionScope? scope = null) |
| RecordSkipped | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1951 | 6 | 1 | private void RecordSkipped( |
| SkipAction | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1972 | 13 | 1 | private bool SkipAction( |
| Fail | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1982 | 3 | 1 | private bool Fail(string reason, IReadOnlyList<ExecutionStepCheck>? stepChecks = null) |
| EnsureRunning | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1991 | 2 | 1 | private void EnsureRunning() |
| RequireCommittedId | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1999 | 7 | 1 | private long RequireCommittedId( |
| LatestFaultCommitId | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:2015 | 3 | 1 | private long? LatestFaultCommitId(int? executionId) |
| Emit | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:2021 | 11 | 1 | private void Emit(ExecutionEvent executionEvent) |
| EnsureNotObserving | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:2065 | 5 | 1 | private void EnsureNotObserving() |
| ZoneByIndex | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:2073 | 10 | 1 | private Zone ZoneByIndex(int index) => index switch |
| TryResolveBoundaryZone | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:2086 | 3 | 1 | private bool TryResolveBoundaryZone( |
| Describe | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:9 | 13 | 5 | public abstract string Describe(); |
| Describe | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:43 | 13 | 5 | public override string Describe() |
| Describe | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:66 | 13 | 5 | public override string Describe() => $"{ZoneName} {Kind}：{Source} → {Target}"; |
| Describe | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:72 | 13 | 5 | public override string Describe() => $"推进阶段 {FromPhase} → {ToPhase}"; |
| ToString | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:93 | 133 | 24 | public override string ToString() => |
| FindBest | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityMatcher.cs:12 | 9 | 3 | public static ModelFeasibilityPath? FindBest( |
| FindBest | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityMatcher.cs:18 | 9 | 3 | public static ModelFeasibilityPath? FindBest( |
| DemandCost | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityMatcher.cs:387 | 10 | 2 | private static int DemandCost(ModelJarLineage option, int finalZone) => |
| PartialDemandCapacityAllows | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityMatcher.cs:390 | 4 | 2 | private static bool PartialDemandCapacityAllows( |
| ZoneAt | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityMatcher.cs:404 | 7 | 3 | private static Zone ZoneAt(World world, int index) => index switch |
| PredictedCost | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:73 | 42 | 8 | public int PredictedCost(World world) |
| MatchesOrder | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:82 | 11 | 6 | public bool MatchesOrder(OrderDemand order) |
| Matches | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:94 | 23 | 9 | public bool Matches(World world) |
| BuildPlan | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:140 | 5 | 5 | public ModelPlan BuildPlan(ModelWorld model, World world) |
| TryResolveLiquidFlow | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:200 | 4 | 1 | private bool TryResolveLiquidFlow( |
| TrySchedule | internal | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:285 | 9 | 3 | internal static bool TrySchedule( |
| ZoneAt | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:295 | 7 | 3 | private static Zone ZoneAt(World world, int index) => index switch |
| Solve | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:329 | 28 | 9 | public static ModelFeasibilityResult Solve(World world, OrderDemand order, int maxPaths = 100_000) |
| Options | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:495 | 2 | 1 | private static IEnumerable<ModelJarLineage> Options( |
| PartialDemandCapacityAllows | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:542 | 4 | 2 | private static bool PartialDemandCapacityAllows( |
| CapacityRulesAllow | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:555 | 2 | 1 | private static bool CapacityRulesAllow( |
| PathKey | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:586 | 2 | 1 | private static string PathKey(ModelFeasibilityPath path) => path.Signature; |
| FindBest | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityQuantitySolver.cs:22 | 9 | 3 | public static ModelFeasibilityPath? FindBest( |
| DemandCost | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityQuantitySolver.cs:380 | 10 | 2 | private static int DemandCost(ModelJarLineage option, int finalZone) => |
| ZoneAt | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityQuantitySolver.cs:383 | 7 | 3 | private static Zone ZoneAt(World world, int index) => index switch |
| ContainsPath | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:88 | 4 | 4 | public bool ContainsPath(ModelFeasibilityPath path) |
| Create | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:130 | 175 | 37 | public static ModelFeasibilityRuleSpace Create(World world, OrderDemand order) |
| Empty | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:173 | 101 | 34 | private static ModelFeasibilityRuleSpace Empty( |
| BuildDemandAlternatives | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:181 | 2 | 1 | private static IEnumerable<ModelJarLineage> BuildDemandAlternatives( |
| BuildHelperAlternatives | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:229 | 2 | 1 | private static IEnumerable<ModelJarLineage> BuildHelperAlternatives(int zone, Workbench bench) |
| BuildRuleSpace | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:15 | 30 | 7 | public static ModelFeasibilityRuleSpace BuildRuleSpace(World world, OrderDemand order) => |
| FindBestMatchingPath | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:19 | 13 | 5 | public static ModelFeasibilityPath? FindBestMatchingPath( |
| FindBestMatchingPath | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:26 | 13 | 5 | public static ModelFeasibilityPath? FindBestMatchingPath( |
| FindBestMatchingPathLegacy | internal | v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:34 | 14 | 3 | internal static ModelFeasibilityPath? FindBestMatchingPathLegacy( |
| FindBestMatchingPathLegacy | internal | v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:41 | 14 | 3 | internal static ModelFeasibilityPath? FindBestMatchingPathLegacy( |
| FindBestMatchingPathByQuantity | internal | v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:49 | 10 | 3 | internal static ModelFeasibilityPath? FindBestMatchingPathByQuantity( |
| Solve | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:60 | 28 | 9 | public static ModelFeasibilityResult Solve( |
| ToString | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:9 | 133 | 24 | public override string ToString() => Operated ? $"{Type}*" : Type.ToString(); |
| From | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:79 | 15 | 9 | public static ModelWorkbench? From(Workbench? workbench) |
| IsMainTypeId | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:90 | 9 | 2 | public bool IsMainTypeId(JarTypeId typeId) => _main.Contains(typeId); |
| IsMainShape | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:92 | 1 | 1 | public bool IsMainShape(ShapeId shape) => IsMainTypeId((JarTypeId)shape); |
| ReshapeTargetTypeIds | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:94 | 2 | 1 | public IReadOnlyList<JarTypeId> ReshapeTargetTypeIds(JarTypeId source) |
| ReshapeTargets | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:104 | 1 | 1 | public IReadOnlyList<ShapeId> ReshapeTargets(ShapeId source) => |
| Build | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelStage.cs:33 | 5 | 5 | public static IReadOnlyList<ModelStage> Build(ModelWorld world, IReadOnlyList<ModelAction> actions) |
| Clone | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:53 | 4 | 3 | public ModelState Clone() => new(this); |
| JarsOf | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:55 | 2 | 2 | public IReadOnlyDictionary<ModelJar, int> JarsOf(int zone) => _jarsViews[zone]; |
| CountOf | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:57 | 3 | 1 | public int CountOf(int zone, ModelJar jar) => |
| JarCountOf | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:60 | 4 | 3 | public int JarCountOf(int zone) => _jars[zone].Values.Sum(); |
| JarOccupancyOf | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:63 | 2 | 2 | public int JarOccupancyOf(int zone) => JarCountOf(zone) + _blockedJars[zone]; |
| AddBlockedJar | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:65 | 2 | 2 | public void AddBlockedJar(int zone, int count) |
| LiquidOccupancyOf | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:72 | 4 | 2 | public int LiquidOccupancyOf(int zone) => |
| LiquidOccupancyOf | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:75 | 4 | 2 | public int LiquidOccupancyOf(int zone, LiquidMark type) => |
| AddBlockedLiquid | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:78 | 2 | 2 | public void AddBlockedLiquid(int zone, LiquidMark type, int count) |
| LiquidTypeOf | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:85 | 5 | 3 | public LiquidMark LiquidTypeOf(int zone) => _liquids[zone].Count switch |
| SetLiquidType | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:92 | 2 | 2 | public void SetLiquidType(int zone, LiquidMark type) |
| LiquidCountOf | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:99 | 5 | 2 | public int LiquidCountOf(int zone) => _liquids[zone].Values.Sum(); |
| LiquidCountOf | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:101 | 5 | 2 | public int LiquidCountOf(int zone, LiquidMark type) => _liquids[zone].GetValueOrDefault(type); |
| LiquidsOf | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:103 | 1 | 1 | public IReadOnlyDictionary<LiquidMark, int> LiquidsOf(int zone) => |
| SetPhase | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:106 | 2 | 2 | public void SetPhase(int phase) |
| AddJar | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:112 | 373 | 56 | public void AddJar(int zone, ModelJar jar, int count) |
| RemoveJar | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:118 | 28 | 14 | public void RemoveJar(int zone, ModelJar jar, int count) |
| SetLiquid | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:135 | 1 | 1 | public void SetLiquid(int zone, LiquidMark type, int count) |
| SetLiquids | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:144 | 2 | 2 | public void SetLiquids(int zone, IReadOnlyDictionary<LiquidMark, int> stocks) |
| AddLiquid | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:155 | 34 | 15 | public void AddLiquid(int zone, LiquidMark type, int count) |
| RemoveLiquid | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:162 | 22 | 12 | public void RemoveLiquid(int zone, LiquidMark type, int count) |
| Key | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:172 | 2 | 1 | public string Key() |
| ApplyGate | internal | v3/src/JarSystem.V3.Core/Solving/Model/ModelStateTransitions.cs:10 | 2 | 2 | internal static void ApplyGate( |
| ApplyWorkbench | internal | v3/src/JarSystem.V3.Core/Solving/Model/ModelStateTransitions.cs:30 | 2 | 2 | internal static void ApplyWorkbench(ModelState state, WorkbenchAction action) |
| TryApply | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorkbenchLiquidScheduler.cs:14 | 21 | 5 | public bool TryApply(ModelJarLineage operation, out ModelWorkbenchLiquidState next) |
| TrySchedule | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorkbenchLiquidScheduler.cs:46 | 9 | 3 | public static bool TrySchedule( |
| FindNext | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorkbenchLiquidScheduler.cs:94 | 4 | 1 | private static int FindNext( |
| From | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:37 | 15 | 9 | public static ModelWorld From(World world, OrderDemand order) |
| OperationsZone | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:100 | 1 | 1 | public int OperationsZone(int phase) => Route[(phase - 1) / 2].ToZone; |
| WorkbenchAt | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:102 | 1 | 1 | public ModelWorkbench? WorkbenchAt(int zone) => zone switch |
| CopyZone | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:109 | 5 | 1 | private static void CopyZone(ModelState state, int index, Zone zone, bool includeAllLiquids = false) |
| Snapshot | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:111 | 35 | 10 | public MonitorSnapshot Snapshot() => new( |
| Readout | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:117 | 25 | 8 | public OrderReadout Readout(OrderDemand order) => _readouts[IndexOf(order)]; |
| Fulfill | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:120 | 5 | 4 | public void Fulfill(OrderDemand order) |
| Abort | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:128 | 26 | 16 | public void Abort(OrderDemand order) |
| RunTick | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:136 | 21 | 5 | public void RunTick() |
| SetOutcome | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:167 | 3 | 1 | private void SetOutcome(OrderDemand order, OrderOutcome outcome) |
| IndexOf | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:174 | 11 | 3 | private int IndexOf(OrderDemand order) |
| RuleSpaceFor | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:185 | 2 | 1 | private ModelFeasibilityRuleSpace RuleSpaceFor(OrderDemand order) |
| BuildReadout | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:201 | 4 | 1 | private OrderReadout BuildReadout(OrderDemand order, OrderOutcome outcome) |
| ToDemand | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:53 | 12 | 5 | public OrderDemand ToDemand(OrderType type) |
| IsKnownShape | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:92 | 5 | 2 | public static bool IsKnownShape(ShapeId shape) => shape.Id > 0; |
| TierFor | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:95 | 4 | 2 | public static OrderTier TierFor(int total) => total switch |
| TierName | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:103 | 4 | 1 | public static string TierName(OrderTier tier) => tier switch |
| LiquidName | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:111 | 10 | 3 | public static string LiquidName(LiquidMark liquid) => liquid switch |
| PolarityName | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:119 | 3 | 1 | public static string PolarityName(OrderPolarity polarity) => polarity switch |
| Create | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:130 | 175 | 37 | public static OrderTemplate Create( |
| Classify | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:160 | 10 | 4 | public static OrderProfile Classify(IEnumerable<OrderDemandLine> demand) |
| Validate | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:171 | 28 | 10 | public static IReadOnlyList<string> Validate(OrderTemplate template) |
| Ingest | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:220 | 3 | 2 | public static OrderTemplate Ingest(OrderTemplate template) |
| TryClassify | private | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:232 | 3 | 1 | private static bool TryClassify( |
| Line | private | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:343 | 64 | 3 | private static OrderDemandLine Line(JarShapeKind shape, LiquidMark liquid, int count) => |
| BuildTemplates | private | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:346 | 2 | 1 | private static IReadOnlyList<OrderTemplate> BuildTemplates() |
| Text | public | v3/src/JarSystem.V3.Core/Solving/OrderStatus.cs:39 | 3 | 2 | public static string Text(OrderStatus status) => status switch |
| Map | public | v3/src/JarSystem.V3.Core/Solving/OrderStatus.cs:52 | 20 | 3 | public static OrderStatus Map( |
| Check | public | v3/src/JarSystem.V3.Core/Solving/WorldInvariants.cs:11 | 12 | 3 | public static IReadOnlyList<string> Check(World world) => Check(world, null); |
| Check | public | v3/src/JarSystem.V3.Core/Solving/WorldInvariants.cs:17 | 12 | 3 | public static IReadOnlyList<string> Check(World world, IEnumerable<Execution>? executions) |
| Fulfill | internal | v3/src/JarSystem.V3.Core/Solving/WorldMonitor.cs:23 | 5 | 4 | internal void Fulfill(OrderDemand order) => _monitor.Fulfill(order); |
| Abort | internal | v3/src/JarSystem.V3.Core/Solving/WorldMonitor.cs:25 | 26 | 16 | internal void Abort(OrderDemand order) => _monitor.Abort(order); |
| Snapshot | public | v3/src/JarSystem.V3.Core/Solving/WorldMonitor.cs:35 | 35 | 10 | public MonitorSnapshot Snapshot() => _monitor.Snapshot(); |
| Readout | public | v3/src/JarSystem.V3.Core/Solving/WorldMonitor.cs:37 | 25 | 8 | public OrderReadout Readout(OrderDemand order) => _monitor.Readout(order); |
| TickOnce | public | v3/src/JarSystem.V3.Core/Solving/WorldMonitor.cs:40 | 8 | 3 | public void TickOnce() => _monitor.RunTick(); |
| TryStart | public | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:48 | 32 | 8 | public bool TryStart(OrderDemand order, out Execution? execution) |
| TryStart | public | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:67 | 32 | 8 | public bool TryStart( |
| RemoveExecution | public | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:94 | 1 | 1 | public bool RemoveExecution(Execution execution) |
| Tick | public | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:104 | 28 | 9 | public SchedulerTick Tick() |
| DescribeBlockedExecutions | private | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:191 | 2 | 1 | private IReadOnlyList<string> DescribeBlockedExecutions() |
| RunUntilIdle | public | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:237 | 36 | 15 | public SchedulerRun RunUntilIdle(int maxTicks = 10_000) |
| IsTerminal | private | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:261 | 6 | 1 | private static bool IsTerminal(ExecutionState state) => |
| Create | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:109 | 175 | 37 | public static V3WorldSession Create(V3WorldOptions? options = null) => |
| CreateWithCoreConfiguration | internal | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:116 | 6 | 3 | internal static V3WorldSession CreateWithCoreConfiguration( |
| CreateWorkbench | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:126 | 12 | 7 | public V3WorkbenchId CreateWorkbench(V3WorkbenchDefinition definition) |
| AttachWorkbench | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:140 | 41 | 12 | public V3CommandResult AttachWorkbench(V3Zone slot, V3WorkbenchId workbenchId) |
| DetachWorkbench | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:156 | 28 | 11 | public V3CommandResult DetachWorkbench(V3Zone slot) |
| AddJar | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:170 | 373 | 56 | public V3CommandResult AddJar( |
| AddJar | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:191 | 373 | 56 | public V3CommandResult AddJar( |
| RemoveJar | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:216 | 28 | 14 | public V3CommandResult RemoveJar(V3ResourceAddress source, V3JarId jarId) |
| TransferJar | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:236 | 24 | 11 | public V3CommandResult TransferJar( |
| AddLiquid | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:255 | 34 | 15 | public V3CommandResult AddLiquid(V3ResourceAddress target, V3Liquid type, int count) |
| RemoveLiquid | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:273 | 22 | 12 | public V3CommandResult RemoveLiquid(V3ResourceAddress source, int count) |
| TransferLiquid | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:286 | 12 | 8 | public V3CommandResult TransferLiquid( |
| PreviewOrder | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:309 | 21 | 7 | public V3OrderPreview PreviewOrder(V3OrderRequest request) |
| StartOrder | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:334 | 38 | 12 | public V3CommandResult StartOrder(V3OrderRequest request, out V3ExecutionHandle executionHandle) |
| AbortExecution | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:368 | 12 | 5 | public V3CommandResult AbortExecution(V3ExecutionHandle handle, string reason) |
| AdvanceTick | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:407 | 15 | 8 | public V3SchedulerTick AdvanceTick() |
| AdvanceTicks | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:419 | 13 | 8 | public IReadOnlyList<V3SchedulerTick> AdvanceTicks(int count) |
| RunUntilIdle | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:428 | 36 | 15 | public V3SchedulerRun RunUntilIdle(int maxTicks = 10_000) |
| TryGetExecution | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:440 | 23 | 9 | public bool TryGetExecution(V3ExecutionHandle handle, out V3ExecutionSnapshot? snapshot) |
| CaptureSnapshot | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:453 | 136 | 18 | public V3WorldSnapshot CaptureSnapshot() |
| GetCommits | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:489 | 13 | 7 | public IReadOnlyList<V3CommitRecord> GetCommits(long afterCommitId = 0, int maxCount = 128) |
| GetExecutionEvents | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:514 | 16 | 7 | public IReadOnlyList<V3ExecutionEvent> GetExecutionEvents(V3ExecutionHandle handle) |
| ProjectJar | unknown | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:520 | 2 | 1 | static V3ExecutionJar ProjectJar(V3WorldSession session, V3Domain.Jar jar) => |
| EnsureCanDispose | internal | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:657 | 3 | 2 | internal void EnsureCanDispose() |
| Dispose | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:663 | 15 | 8 | public void Dispose() |
| ReconcileActiveJarIndexes | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:717 | 2 | 1 | private void ReconcileActiveJarIndexes() |
| CaptureCommitZone | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:744 | 1 | 1 | private V3ZoneSnapshot CaptureCommitZone(V3Domain.ZoneResourceSnapshot zone) |
| CaptureCommitWorkbench | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:783 | 2 | 1 | private V3WorkbenchSnapshot CaptureCommitWorkbench(V3Domain.ZoneResourceSnapshot zone) |
| FindSlotGeneration | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:818 | 3 | 1 | private int FindSlotGeneration(V3Domain.WorkbenchId workbenchId) |
| CaptureZone | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:827 | 5 | 1 | private V3ZoneSnapshot CaptureZone(V3Zone id, V3Domain.Zone zone) |
| CaptureWorkbench | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:862 | 2 | 1 | private V3WorkbenchSnapshot CaptureWorkbench(V3WorkbenchId id, V3Domain.Workbench workbench) |
| CaptureExecution | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:900 | 3 | 1 | private V3ExecutionSnapshot CaptureExecution(V3Solving.Execution execution) => |
| FindExecutionHandle | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:914 | 3 | 1 | private V3ExecutionHandle? FindExecutionHandle(int? executionId) |
| AddJarToWorld | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:926 | 3 | 1 | private V3CommandResult AddJarToWorld( |
| IsJarInWorld | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:981 | 2 | 1 | private bool IsJarInWorld(V3Domain.Jar jar) => |
| RegisterJar | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:987 | 6 | 3 | private V3JarId RegisterJar(V3Domain.Jar jar) |
| UnregisterJar | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1016 | 3 | 1 | private void UnregisterJar(V3Domain.Jar jar, V3JarId id) |
| GetJarId | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1026 | 9 | 1 | private static V3JarId GetJarId(V3Domain.Jar jar) => new(jar.Id.Value); |
| RegisterWorkbench | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1028 | 6 | 3 | private void RegisterWorkbench(V3Domain.Workbench workbench) |
| CreateCoreWorkbench | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1036 | 4 | 1 | private V3Domain.Workbench CreateCoreWorkbench(V3WorkbenchDefinition definition) |
| ResolveShapeId | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1059 | 3 | 1 | private int ResolveShapeId(string name) => |
| TryCreateOrderDemand | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1064 | 3 | 1 | private V3CommandResult TryCreateOrderDemand( |
| CaptureOrderPreview | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1090 | 2 | 1 | private V3OrderPreview CaptureOrderPreview(V3Solving.Execution prepared) |
| RejectedPreview | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1169 | 4 | 1 | private V3OrderPreview RejectedPreview( |
| ToApiZone | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1183 | 7 | 1 | private static V3Zone ToApiZone(int zone) => zone switch |
| TryResolveAddress | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1192 | 6 | 1 | private bool TryResolveAddress(V3ResourceAddress address, out V3Domain.Zone zone, out V3CommandResult error) |
| TryResolveCoreAddress | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1241 | 5 | 1 | private bool TryResolveCoreAddress( |
| GetCoreZone | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1294 | 6 | 1 | private V3Domain.Zone GetCoreZone(V3Zone zone) => zone switch |
| CheckWritable | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1303 | 13 | 1 | private V3CommandResult? CheckWritable() |
| EnsureWritable | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1314 | 5 | 1 | private void EnsureWritable() |
| EnsureReadable | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1320 | 8 | 1 | private void EnsureReadable() |
| EnsureOwnerThread | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1326 | 3 | 1 | private void EnsureOwnerThread() |
| TrackFault | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1332 | 10 | 1 | private void TrackFault(V3Domain.WorldCommandResult result) |
| NotifyStateChanged | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1337 | 16 | 1 | private void NotifyStateChanged(string reason) |
| EnsureBootstrap | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1363 | 4 | 1 | private static void EnsureBootstrap(V3Domain.WorldCommandResult result) |
| Map | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1369 | 20 | 3 | private static V3CommandResult Map(V3Domain.WorldCommandResult result) |
| ToCore | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1386 | 13 | 1 | private V3Domain.JarType ToCore(V3JarType type) |
| ToCore | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1393 | 13 | 1 | private static V3Domain.LiquidMark ToCore(V3Liquid liquid) => liquid switch |
| ToApi | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1401 | 44 | 1 | private V3JarType ToApi(V3Domain.ShapeId shapeId, V3Domain.LiquidMark liquid) |
| ToApi | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1408 | 44 | 1 | private V3JarType ToApi(V3Domain.JarType type) |
| ValidateShapeCatalog | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1415 | 2 | 1 | private static IReadOnlyList<V3ShapeDefinition> ValidateShapeCatalog( |
| ToApi | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1438 | 44 | 1 | private static V3Liquid ToApi(V3Domain.LiquidMark liquid) => liquid switch |
| ToApi | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1446 | 44 | 1 | private static V3WorkbenchId ToApi(V3Domain.WorkbenchId id) => new(id.Value); |
| ToApi | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:1448 | 44 | 1 | private V3Zone ToApi(V3Domain.Zone zone) |
| Command | unknown | v3/src/JarSystem.V3.Web/Program.cs:426 | 8 | 1 | static IResult Command(V3SessionDispatcher host, Func<V3WorldSession, V3CommandResult> command) => |
| CommandFailure | unknown | v3/src/JarSystem.V3.Web/Program.cs:434 | 5 | 1 | static IResult CommandFailure(V3CommandResult result) => result.ErrorCode switch |
| RecordInitialResourceJars | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:92 | 3 | 2 | public void RecordInitialResourceJars(V3WorldSnapshot snapshot) |
| CreateJarProducer | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:147 | 10 | 3 | private static Producer CreateJarProducer( |
| CreateJarProducer | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:169 | 10 | 3 | public SupplyProducerSnapshot CreateJarProducer( |
| CreateLiquidProducer | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:188 | 3 | 3 | public SupplyProducerSnapshot CreateLiquidProducer( |
| UpdateProducer | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:204 | 10 | 3 | public SupplyProducerSnapshot UpdateProducer( |
| DeleteProducer | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:240 | 6 | 3 | public void DeleteProducer(string producerId) |
| AddProducer | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:248 | 3 | 1 | private SupplyProducerSnapshot AddProducer(Producer producer) |
| ValidateProducerNumbers | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:256 | 4 | 1 | private static void ValidateProducerNumbers(int units, int interval, int capacity, int delivery) |
| RecordManualJarInjection | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:264 | 3 | 3 | public void RecordManualJarInjection(V3JarType type, int count = 1) |
| RecordManualLiquidInjection | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:271 | 3 | 3 | public void RecordManualLiquidInjection(V3Liquid type, int count) |
| GetSourceLedger | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:279 | 8 | 3 | public IReadOnlyList<ResourceSourceLedgerEntry> GetSourceLedger(V3WorldSnapshot snapshot) |
| Snapshot | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:311 | 35 | 10 | public SupplyCycleSnapshot Snapshot() => new( |
| AdvanceSupplyCycle | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:316 | 21 | 4 | public SupplyCycleSnapshot AdvanceSupplyCycle(V3WorldSession session) |
| AdvanceSimulationCycle | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:353 | 3 | 3 | public SupplyCycleSnapshot AdvanceSimulationCycle(V3WorldSession session) |
| SetPaused | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:360 | 5 | 3 | public SupplyProducerSnapshot SetPaused(string producerId, bool paused) |
| SetRate | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:367 | 7 | 3 | public SupplyProducerSnapshot SetRate(string producerId, int unitsPerInterval, int intervalCycles) |
| Deliver | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:378 | 4 | 2 | private void Deliver(V3WorldSession session, Producer producer) |
| Record | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:435 | 19 | 2 | private void Record(Producer producer, int count, long commitId, string identityRange) |
| ScaleAccumulatorProgress | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:443 | 3 | 1 | private static int ScaleAccumulatorProgress(int accumulator, int previousInterval, int newInterval) |
| JarResourceKey | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:449 | 7 | 1 | private static string JarResourceKey(V3JarType type) => |
| LiquidResourceKey | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:452 | 7 | 1 | private static string LiquidResourceKey(V3Liquid type) => |
| LiquidName | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:455 | 10 | 3 | private static string LiquidName(V3Liquid type) => type switch |
| Find | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:463 | 5 | 1 | private Producer Find(string id) => |
| CreateIdentity | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:467 | 2 | 1 | private static Guid CreateIdentity(string producerId, long sequence) |
| ToSnapshot | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:473 | 5 | 1 | private static SupplyProducerSnapshot ToSnapshot(Producer producer) |
| Run | private | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:79 | 63 | 16 | private void Run() |
| CreateDemoOptions | private | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:102 | 2 | 1 | private static V3WorldOptions CreateDemoOptions() |
| RecreateWorld | public | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:124 | 7 | 4 | public object RecreateWorld(V3WorldOptions options) |
| Dispose | public | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:164 | 15 | 8 | public void Dispose() |
| ToContract | public | v3/src/JarSystem.V3.Web/WebApiContracts.cs:31 | 4 | 2 | public static V3OrderRequest ToContract(this OrderRequest request) |
| Snapshot | public | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:36 | 35 | 10 | public SimulationRunnerSnapshot Snapshot() |
| Start | public | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:41 | 5 | 5 | public SimulationRunnerSnapshot Start(int intervalMilliseconds) |
| Stop | public | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:54 | 2 | 2 | public SimulationRunnerSnapshot Stop() |
| ExecuteAsync | protected | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:63 | 1 | 1 | protected override async Task ExecuteAsync(CancellationToken stoppingToken) |
| SnapshotLocked | private | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:119 | 4 | 1 | private SimulationRunnerSnapshot SnapshotLocked() => new( |
| PublicTypes | test | v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:12 | 3 | 1 | private static string[] PublicTypes(string assemblyName) |
| TypeName | test | v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:22 | 4 | 1 | private static string TypeName(Type type) |
| PublicMethodSignatures | test | v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:34 | 2 | 1 | private static string[] PublicMethodSignatures(Type type) => |
| PublicPropertySignatures | test | v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:42 | 3 | 1 | private static string[] PublicPropertySignatures(Type type) => |
| RuntimePublicMembersAreStable | test | v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:49 | 1 | 1 | public void RuntimePublicMembersAreStable() |
| CoreContractDtoPropertiesAndEnumValuesAreStable | test | v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:95 | 1 | 1 | public void CoreContractDtoPropertiesAndEnumValuesAreStable() |
| ContractsPublicSurfaceIsStable | test | v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:158 | 1 | 1 | public void ContractsPublicSurfaceIsStable() |
| RuntimePublicSurfaceIsStable | test | v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:219 | 1 | 1 | public void RuntimePublicSurfaceIsStable() |
| CreateWorld | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:15 | 87 | 8 | private static World CreateWorld() => new(TestData.MainWorkbench(), TestData.Secondary()); |
| params | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:17 | 16 | 16 | private static OrderDemand Demand(OrderType type, params (string Shape, LiquidMark Liquid, int Count)[] items) |
| EnvelopeIdentifiesCommittedTransition | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:29 | 1 | 1 | public void EnvelopeIdentifiesCommittedTransition() |
| RejectedTransitionDoesNotProduceCommitIdentity | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:49 | 1 | 1 | public void RejectedTransitionDoesNotProduceCommitIdentity() |
| ObserverSeesCommitIdentityAndFacts | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:69 | 1 | 1 | public void ObserverSeesCommitIdentityAndFacts() |
| FaultedTransitionRejectsLaterOrdinaryCommands | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:89 | 1 | 1 | public void FaultedTransitionRejectsLaterOrdinaryCommands() |
| FaultRecordIdentifiesFailedPhase | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:114 | 1 | 1 | public void FaultRecordIdentifiesFailedPhase() |
| DeliverPublishesThreeFactsInOneCommit | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:138 | 1 | 1 | public void DeliverPublishesThreeFactsInOneCommit() |
| GateCapacityTruncatesToFreeSlots | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:158 | 1 | 1 | public void GateCapacityTruncatesToFreeSlots(int capacity, int blockers, int expectedMoved) |
| GateRejectsLiquidOverCapacity | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:180 | 1 | 1 | public void GateRejectsLiquidOverCapacity() |
| ExpansionResultCopiesAndProtectsAllInputCollections | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:205 | 1 | 1 | public void ExpansionResultCopiesAndProtectsAllInputCollections() |
| TransitionScopeReadOnlyViewsCannotBypassCommitGuards | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:237 | 1 | 1 | public void TransitionScopeReadOnlyViewsCannotBypassCommitGuards() |
| IntentLedgerReadOnlyViewsDoNotExposeMutableBackingCollections | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:258 | 1 | 1 | public void IntentLedgerReadOnlyViewsDoNotExposeMutableBackingCollections() |
| BusinessIntentExpectedFactKindsAreSnapshottedAndReadOnly | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:284 | 1 | 1 | public void BusinessIntentExpectedFactKindsAreSnapshottedAndReadOnly() |
| LedgerFreezesAndRejectsFurtherIntents | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:305 | 1 | 1 | public void LedgerFreezesAndRejectsFurtherIntents() |
| LedgerRejectsAfterApplied | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:325 | 1 | 1 | public void LedgerRejectsAfterApplied() |
| SuccessfulTransitionMissingExpectedBusinessFactEntersCommitFault | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:348 | 1 | 1 | public void SuccessfulTransitionMissingExpectedBusinessFactEntersCommitFault() |
| GateOpenedFactCarriesAcceptedPrefixAndStopReason | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:382 | 1 | 1 | public void GateOpenedFactCarriesAcceptedPrefixAndStopReason() |
| CommitDiagnosticsStayBounded | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:404 | 1 | 1 | public void CommitDiagnosticsStayBounded() |
| OnCommitted | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:441 | 13 | 7 | public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) |
| OnCommitted | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:452 | 13 | 7 | public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) => |
| QueueHeadCheckIsReadOnlyAndApplyConsumesFrozenResult | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:457 | 1 | 1 | public void QueueHeadCheckIsReadOnlyAndApplyConsumesFrozenResult() |
| QueueHeadCheckRejectsForeignJarWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:480 | 1 | 1 | public void QueueHeadCheckRejectsForeignJarWithoutSideEffects() |
| TransferCheckRejectsFullTargetWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:497 | 1 | 1 | public void TransferCheckRejectsFullTargetWithoutSideEffects() |
| ReservedLiquidCheckRejectsWhenAllAvailableIsReserved | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:515 | 1 | 1 | public void ReservedLiquidCheckRejectsWhenAllAvailableIsReserved() |
| DeliverCheckRejectsForeignOwnershipWithoutRemoving | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:531 | 1 | 1 | public void DeliverCheckRejectsForeignOwnershipWithoutRemoving() |
| AddJarCheckRejectsFullZoneWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:547 | 1 | 1 | public void AddJarCheckRejectsFullZoneWithoutSideEffects() |
| RemoveLiquidCheckRejectsReservedWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:562 | 1 | 1 | public void RemoveLiquidCheckRejectsReservedWithoutSideEffects() |
| QueueVersionMovesIndependentlyFromWorldVersion | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:577 | 1 | 1 | public void QueueVersionMovesIndependentlyFromWorldVersion() |
| CommitObservationQueueVersionsCannotBeMutatedByObservers | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:592 | 1 | 1 | public void CommitObservationQueueVersionsCannotBeMutatedByObservers() |
| QueueChangesAreCommittedWithOwnVersionAndFacts | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:623 | 1 | 1 | public void QueueChangesAreCommittedWithOwnVersionAndFacts() |
| AbortRecordsPerQueueCancellation | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:653 | 1 | 1 | public void AbortRecordsPerQueueCancellation() |
| CommitContractTypesStayInternal | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:681 | 1 | 1 | public void CommitContractTypesStayInternal() |
| FaultRecordCarriesPrimitiveProgress | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:716 | 1 | 1 | public void FaultRecordCarriesPrimitiveProgress() |
| GateExpansionRecordsReadDependencies | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:752 | 1 | 1 | public void GateExpansionRecordsReadDependencies() |
| OnCommitted | test | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:798 | 13 | 7 | public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) |
| CreateWorld | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:14 | 87 | 8 | private static World CreateWorld() => new(TestData.MainWorkbench(), TestData.Secondary()); |
| Validate | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:43 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| Apply | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:52 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| ParticipantsMustRegisterBeforeFirstCommit | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:66 | 1 | 1 | public void ParticipantsMustRegisterBeforeFirstCommit() |
| DuplicateFactKindRegistrationIsRejected | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:80 | 1 | 1 | public void DuplicateFactKindRegistrationIsRejected() |
| ParticipantFactKindsAreSnapshottedAtRegistration | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:92 | 1 | 1 | public void ParticipantFactKindsAreSnapshottedAtRegistration() |
| ParticipantRegistrationRejectsDuplicateAndBlankFactKinds | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:115 | 1 | 1 | public void ParticipantRegistrationRejectsDuplicateAndBlankFactKinds() |
| ParticipantContextCollectionsAreReadOnlySnapshots | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:127 | 1 | 1 | public void ParticipantContextCollectionsAreReadOnlySnapshots() |
| ParticipantValidatesThenAppliesWithFacts | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:158 | 1 | 1 | public void ParticipantValidatesThenAppliesWithFacts() |
| ParticipantRejectionBeforeMutationIsReturnedWithoutCommit | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:180 | 1 | 1 | public void ParticipantRejectionBeforeMutationIsReturnedWithoutCommit() |
| ParticipantRejectionBeforeMutationDoesNotConsumeCommitId | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:205 | 1 | 1 | public void ParticipantRejectionBeforeMutationDoesNotConsumeCommitId() |
| ParticipantRejectionAfterMutationEntersCommitFault | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:241 | 1 | 1 | public void ParticipantRejectionAfterMutationEntersCommitFault() |
| ParticipantApplyExceptionEntersCommitFault | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:266 | 1 | 1 | public void ParticipantApplyExceptionEntersCommitFault() |
| ParticipantsApplyInRegistrationOrder | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:289 | 1 | 1 | public void ParticipantsApplyInRegistrationOrder() |
| FaultRecordCarriesFactKindsAndAppliedParticipants | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:320 | 1 | 1 | public void FaultRecordCarriesFactKindsAndAppliedParticipants() |
| SnapshotCarriesQueueVersion | test | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:348 | 1 | 1 | public void SnapshotCarriesQueueVersion() |
| params | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:15 | 16 | 16 | private static OrderDemand Demand(OrderType type, params (string Shape, LiquidMark Liquid, int Count)[] lines) => |
| ShapeId | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:18 | 63 | 12 | new JarType(new ShapeId(line.Shape), line.Liquid), |
| EmptyWorld | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:21 | 11 | 1 | private static World EmptyWorld() => new(null, null); |
| MainOnlyWorld | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:23 | 3 | 1 | private static World MainOnlyWorld() => new(TestData.MainWorkbench(), null); |
| SecondaryOnlyWorld | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:25 | 2 | 1 | private static World SecondaryOnlyWorld() => new(null, TestData.Secondary()); |
| WorldCreatesWithBothSlotsEmpty | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:28 | 1 | 1 | public void WorldCreatesWithBothSlotsEmpty() |
| WorldWithBothEmptySlotsCanSeal | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:42 | 1 | 1 | public void WorldWithBothEmptySlotsCanSeal() |
| WorldWithEmptyMainAndAttachedSecondaryCanSeal | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:54 | 1 | 1 | public void WorldWithEmptyMainAndAttachedSecondaryCanSeal() |
| WorldWithAttachedMainAndEmptySecondaryCanSeal | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:64 | 1 | 1 | public void WorldWithAttachedMainAndEmptySecondaryCanSeal() |
| WorldWithBothSlotsAttachedKeepsExistingBehavior | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:74 | 1 | 1 | public void WorldWithBothSlotsAttachedKeepsExistingBehavior() |
| EmptyMainMakesBothRoutesInfeasible | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:89 | 1 | 1 | public void EmptyMainMakesBothRoutesInfeasible() |
| EmptySecondaryKeepsRouteAFeasibleAndRouteBInfeasible | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:105 | 1 | 1 | public void EmptySecondaryKeepsRouteAFeasibleAndRouteBInfeasible() |
| EmptySlotsDoNotProduceNullReferenceWhenTicking | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:120 | 1 | 1 | public void EmptySlotsDoNotProduceNullReferenceWhenTicking() |
| BootstrapAddJarIntoEmptySlotIsRejectedWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:136 | 1 | 1 | public void BootstrapAddJarIntoEmptySlotIsRejectedWithoutSideEffects() |
| BootstrapAddLiquidIntoEmptySlotIsRejectedWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:150 | 1 | 1 | public void BootstrapAddLiquidIntoEmptySlotIsRejectedWithoutSideEffects() |
| EmptySlotBecomesOccupiedThroughAttach | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:164 | 1 | 1 | public void EmptySlotBecomesOccupiedThroughAttach() |
| SchedulerWorksAfterAttachingToConstructionEmptyWorld | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:180 | 1 | 1 | public void SchedulerWorksAfterAttachingToConstructionEmptyWorld() |
| DetachAfterConstructionAttachPreservesInstanceResources | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:195 | 1 | 1 | public void DetachAfterConstructionAttachPreservesInstanceResources() |
| RejectedAttachAfterConstructionAttachLeavesNoSideEffects | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:213 | 1 | 1 | public void RejectedAttachAfterConstructionAttachLeavesNoSideEffects() |
| OrdinaryZonesAreNotMistakenForWorkbenchSlots | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:234 | 1 | 1 | public void OrdinaryZonesAreNotMistakenForWorkbenchSlots() |
| EmptySlotDoesNotAcceptRuntimeJar | test | v3/tests/JarSystem.V3.Tests/ConstructionEmptySlotTests.cs:254 | 1 | 1 | public void EmptySlotDoesNotAcceptRuntimeJar() |
| MainBench | test | v3/tests/JarSystem.V3.Tests/CostAccountingTests.cs:22 | 15 | 3 | private static V3WorkbenchDefinition MainBench() => new( |
| NewSessionWithTwoJars | test | v3/tests/JarSystem.V3.Tests/CostAccountingTests.cs:33 | 5 | 1 | private static V3WorldSession NewSessionWithTwoJars() |
| SnapshotOf | test | v3/tests/JarSystem.V3.Tests/CostAccountingTests.cs:44 | 6 | 1 | private static V3ExecutionSnapshot SnapshotOf(V3WorldSession session, V3ExecutionHandle handle) |
| PreviewReportsPredictedCostWithoutProducingActualCost | test | v3/tests/JarSystem.V3.Tests/CostAccountingTests.cs:51 | 1 | 1 | public void PreviewReportsPredictedCostWithoutProducingActualCost() |
| ActualCostIsCarriedSeparatelyFromPredictedCost | test | v3/tests/JarSystem.V3.Tests/CostAccountingTests.cs:65 | 1 | 1 | public void ActualCostIsCarriedSeparatelyFromPredictedCost() |
| ReadingActualCostNeverOverwritesPredictedCost | test | v3/tests/JarSystem.V3.Tests/CostAccountingTests.cs:87 | 1 | 1 | public void ReadingActualCostNeverOverwritesPredictedCost() |
| MonitorReadoutExposesPredictedCostSeparateFromActualCost | test | v3/tests/JarSystem.V3.Tests/CostAccountingTests.cs:108 | 1 | 1 | public void MonitorReadoutExposesPredictedCostSeparateFromActualCost() |
| AbortedExecutionKeepsTheCostActuallySpentBeforeFailure | test | v3/tests/JarSystem.V3.Tests/CostAccountingTests.cs:138 | 1 | 1 | public void AbortedExecutionKeepsTheCostActuallySpentBeforeFailure() |
| EmptyMainSlot | test | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:15 | 11 | 1 | private static (World World, Zone Slot) EmptyMainSlot() |
| EmptyJar | test | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:25 | 8 | 1 | private static Jar EmptyJar(string shape = "圆") => |
| AddingJarIntoEmptySlotIsRejectedWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:29 | 1 | 1 | public void AddingJarIntoEmptySlotIsRejectedWithoutSideEffects() |
| AddingLiquidIntoEmptySlotIsRejectedWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:44 | 1 | 1 | public void AddingLiquidIntoEmptySlotIsRejectedWithoutSideEffects() |
| RemovingJarFromEmptySlotIsRejected | test | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:59 | 1 | 1 | public void RemovingJarFromEmptySlotIsRejected() |
| RemovingLiquidFromEmptySlotIsRejected | test | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:72 | 1 | 1 | public void RemovingLiquidFromEmptySlotIsRejected() |
| TransferringJarFromEmptySlotIsRejected | test | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:85 | 1 | 1 | public void TransferringJarFromEmptySlotIsRejected() |
| TransferringJarIntoEmptySlotIsRejected | test | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:99 | 1 | 1 | public void TransferringJarIntoEmptySlotIsRejected() |
| TransferringLiquidFromEmptySlotIsRejected | test | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:114 | 1 | 1 | public void TransferringLiquidFromEmptySlotIsRejected() |
| EmptySlotRejectsDirectJarAdd | test | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:125 | 1 | 1 | public void EmptySlotRejectsDirectJarAdd() |
| EmptySlotAcceptsNothingAndReportsEmpty | test | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:136 | 1 | 1 | public void EmptySlotAcceptsNothingAndReportsEmpty() |
| ReattachingWorkbenchReopensSlotForResources | test | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:147 | 1 | 1 | public void ReattachingWorkbenchReopensSlotForResources() |
| params | test | v3/tests/JarSystem.V3.Tests/ExecutionLiquidTransferTests.cs:12 | 16 | 16 | private static OrderDemand Demand(OrderType type, params (string Shape, LiquidMark Liquid, int Count)[] items) |
| ReservedResourceLiquidFollowsGateAndIsConsumedByWorkbenchOperation | test | v3/tests/JarSystem.V3.Tests/ExecutionLiquidTransferTests.cs:24 | 1 | 1 | public void ReservedResourceLiquidFollowsGateAndIsConsumedByWorkbenchOperation() |
| PartialJarGateMovesWholeReservedLiquidBatchAndReleasesUnusedRemainderAtFailure | test | v3/tests/JarSystem.V3.Tests/ExecutionLiquidTransferTests.cs:86 | 1 | 1 | public void PartialJarGateMovesWholeReservedLiquidBatchAndReleasesUnusedRemainderAtFailure() |
| AbortRecordsIdentityOfEachCancelledWorkbenchQueueEntry | test | v3/tests/JarSystem.V3.Tests/ExecutionLiquidTransferTests.cs:177 | 1 | 1 | public void AbortRecordsIdentityOfEachCancelledWorkbenchQueueEntry() |
| AbortRecordsPendingWorkbenchResultEvenWhenNoQueueEntryRemains | test | v3/tests/JarSystem.V3.Tests/ExecutionLiquidTransferTests.cs:215 | 1 | 1 | public void AbortRecordsPendingWorkbenchResultEvenWhenNoQueueEntryRemains() |
| DetachedMain | test | v3/tests/JarSystem.V3.Tests/ExecutionSlotTests.cs:12 | 13 | 4 | private static World DetachedMain() |
| DetachedSecondary | test | v3/tests/JarSystem.V3.Tests/ExecutionSlotTests.cs:20 | 7 | 2 | private static World DetachedSecondary() |
| params | test | v3/tests/JarSystem.V3.Tests/ExecutionSlotTests.cs:28 | 16 | 16 | private static OrderDemand Demand(OrderType type, params (string Shape, LiquidMark Liquid, int Count)[] lines) => |
| ShapeId | test | v3/tests/JarSystem.V3.Tests/ExecutionSlotTests.cs:31 | 63 | 12 | new JarType(new ShapeId(line.Shape), line.Liquid), |
| CreateRejectsOrderWhenMainSlotIsEmpty | test | v3/tests/JarSystem.V3.Tests/ExecutionSlotTests.cs:35 | 1 | 1 | public void CreateRejectsOrderWhenMainSlotIsEmpty() |
| CreateRejectsRouteBWhenSecondarySlotIsEmpty | test | v3/tests/JarSystem.V3.Tests/ExecutionSlotTests.cs:49 | 1 | 1 | public void CreateRejectsRouteBWhenSecondarySlotIsEmpty() |
| SchedulerReportsStartFailureInsteadOfThrowingOnEmptySlot | test | v3/tests/JarSystem.V3.Tests/ExecutionSlotTests.cs:63 | 1 | 1 | public void SchedulerReportsStartFailureInsteadOfThrowingOnEmptySlot() |
| RouteAStillRunsWhenOnlySecondarySlotIsEmpty | test | v3/tests/JarSystem.V3.Tests/ExecutionSlotTests.cs:76 | 1 | 1 | public void RouteAStillRunsWhenOnlySecondarySlotIsEmpty() |
| UserExamplePassesEveryStage | test | v3/tests/JarSystem.V3.Tests/ExecutionStageTests.cs:11 | 1 | 1 | public void UserExamplePassesEveryStage() |
| ExecutionUsesMainHelperLiquidForSecondaryWorkbenchOperation | test | v3/tests/JarSystem.V3.Tests/ExecutionStageTests.cs:34 | 1 | 1 | public void ExecutionUsesMainHelperLiquidForSecondaryWorkbenchOperation() |
| EventsCarrySequenceSchemaAndStage | test | v3/tests/JarSystem.V3.Tests/ExecutionStageTests.cs:62 | 1 | 1 | public void EventsCarrySequenceSchemaAndStage() |
| StageRequirementsKeepOperatedDimension | test | v3/tests/JarSystem.V3.Tests/ExecutionStageTests.cs:81 | 1 | 1 | public void StageRequirementsKeepOperatedDimension() |
| StageCheckIsReadOnly | test | v3/tests/JarSystem.V3.Tests/ExecutionStageTests.cs:96 | 1 | 1 | public void StageCheckIsReadOnly() |
| IntermediateResourceShortageDoesNotDecideOrderFailure | test | v3/tests/JarSystem.V3.Tests/ExecutionStageTests.cs:122 | 1 | 1 | public void IntermediateResourceShortageDoesNotDecideOrderFailure() |
| params | test | v3/tests/JarSystem.V3.Tests/ExecutionStageTests.cs:152 | 16 | 16 | private static OrderDemand Demand(OrderType type, params (string Shape, int Count)[] items) => |
| Demand | test | v3/tests/JarSystem.V3.Tests/ExecutionStepTests.cs:10 | 141 | 16 | private static OrderDemand Demand( |
| UserExampleWorld | test | v3/tests/JarSystem.V3.Tests/ExecutionStepTests.cs:23 | 6 | 1 | private static World UserExampleWorld() |
| UserExampleDemand | test | v3/tests/JarSystem.V3.Tests/ExecutionStepTests.cs:31 | 6 | 1 | private static OrderDemand UserExampleDemand() => |
| PumpOne | test | v3/tests/JarSystem.V3.Tests/ExecutionStepTests.cs:38 | 4 | 1 | private static bool PumpOne(World world) |
| StepAdvancesExactlyOneEvent | test | v3/tests/JarSystem.V3.Tests/ExecutionStepTests.cs:56 | 1 | 1 | public void StepAdvancesExactlyOneEvent() |
| GateNotificationSeesCommittedStateAndCannotSplitTheBatch | test | v3/tests/JarSystem.V3.Tests/ExecutionStepTests.cs:115 | 1 | 1 | public void GateNotificationSeesCommittedStateAndCannotSplitTheBatch() |
| UnexpectedWorkbenchResultIsRecordedAndOrderVerdictIsDeferredToDelivery | test | v3/tests/JarSystem.V3.Tests/ExecutionStepTests.cs:152 | 1 | 1 | public void UnexpectedWorkbenchResultIsRecordedAndOrderVerdictIsDeferredToDelivery() |
| RunEqualsSteppingToCompletion | test | v3/tests/JarSystem.V3.Tests/ExecutionStepTests.cs:193 | 1 | 1 | public void RunEqualsSteppingToCompletion() |
| StepAfterTerminalReturnsFalse | test | v3/tests/JarSystem.V3.Tests/ExecutionStepTests.cs:221 | 1 | 1 | public void StepAfterTerminalReturnsFalse() |
| Demand | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:10 | 141 | 16 | private static OrderDemand Demand( |
| ExecutionDependencies | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:23 | 5 | 1 | private static System.Collections.IDictionary ExecutionDependencies(World world) |
| AssertQueueResultLifecycle | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:32 | 8 | 1 | private static void AssertQueueResultLifecycle( |
| Validate | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:89 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:92 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| Validate | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:103 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:106 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| Validate | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:124 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:127 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| Validate | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:138 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:141 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| Validate | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:152 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:155 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| QueueExecuteCommitFaultRecordsProducedResultWithoutConsumption | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:163 | 1 | 1 | public void QueueExecuteCommitFaultRecordsProducedResultWithoutConsumption() |
| PendingResultLifecycleMatrixHasExactlyOneTerminalDispositionPerIdentity | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:198 | 1 | 1 | public void PendingResultLifecycleMatrixHasExactlyOneTerminalDispositionPerIdentity() |
| RejectedQueueExecutionPublishesProducedResultWithoutAppliedFact | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:381 | 1 | 1 | public void RejectedQueueExecutionPublishesProducedResultWithoutAppliedFact() |
| PendingResultRetainsProductionCommitIdAfterCommitHistoryEviction | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:429 | 1 | 1 | public void PendingResultRetainsProductionCommitIdAfterCommitHistoryEviction() |
| OperationWaitingProjectsEnqueuedQueueEntryAndWorldCommitId | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:473 | 1 | 1 | public void OperationWaitingProjectsEnqueuedQueueEntryAndWorldCommitId() |
| InterleavedExecutionsUseWorldCommitIdInsteadOfLocalEventSequence | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:499 | 1 | 1 | public void InterleavedExecutionsUseWorldCommitIdInsteadOfLocalEventSequence() |
| QueueResultConsumeCommitFaultRecordsResultProducedAndActuallyRemoved | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:569 | 1 | 1 | public void QueueResultConsumeCommitFaultRecordsResultProducedAndActuallyRemoved() |
| ExecutionLockCommitFaultRecordKeepsAllocatedExecutionIdAndResourceEvidence | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:612 | 1 | 1 | public void ExecutionLockCommitFaultRecordKeepsAllocatedExecutionIdAndResourceEvidence() |
| GateCommitFaultPreservesExecutionIdentityAndExposesUnpublishedResourceMutation | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:637 | 1 | 1 | public void GateCommitFaultPreservesExecutionIdentityAndExposesUnpublishedResourceMutation() |
| DeliveryCommitFaultMarksExecutionFaultedWithoutEmittingDelivered | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:669 | 1 | 1 | public void DeliveryCommitFaultMarksExecutionFaultedWithoutEmittingDelivered() |
| DeliveryCommitFaultRetainsReservationReleaseAlreadyApplied | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:690 | 1 | 1 | public void DeliveryCommitFaultRetainsReservationReleaseAlreadyApplied() |
| GateLiquidTransferCommitFaultPreservesMovedReservation | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:738 | 1 | 1 | public void GateLiquidTransferCommitFaultPreservesMovedReservation() |
| UserExampleDelivers | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:801 | 1 | 1 | public void UserExampleDelivers() |
| OccupiedJarCanOnlyBeRemovedByItsExecution | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:832 | 1 | 1 | public void OccupiedJarCanOnlyBeRemovedByItsExecution() |
| FailedExecutionReleasesJarLocksAndLiquidReservations | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:849 | 1 | 1 | public void FailedExecutionReleasesJarLocksAndLiquidReservations() |
| PartialGateTransferIsRecordedAndOnlyFinalDeliveryRejectsTheOrder | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:896 | 1 | 1 | public void PartialGateTransferIsRecordedAndOnlyFinalDeliveryRejectsTheOrder() |
| CrossExecutionCanReuseReturnedJar | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:926 | 1 | 1 | public void CrossExecutionCanReuseReturnedJar() |
| EachJarOperatedOnce | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:954 | 1 | 1 | public void EachJarOperatedOnce() |
| ThrowingObserverCannotInterruptLockOperationOrDelivery | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:980 | 1 | 1 | public void ThrowingObserverCannotInterruptLockOperationOrDelivery() |
| ThrowingObserverCannotInterruptSkippedActionRecording | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:1019 | 1 | 1 | public void ThrowingObserverCannotInterruptSkippedActionRecording() |
| DeliveryDoesNotPartiallyDeliverWhenOneJarLosesOwnership | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:1043 | 1 | 1 | public void DeliveryDoesNotPartiallyDeliverWhenOneJarLosesOwnership() |
| AbortReleasesMultipleLiquidTypesFromOneOrdinaryZone | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:1072 | 1 | 1 | public void AbortReleasesMultipleLiquidTypesFromOneOrdinaryZone() |
| AbortReleasesReservationsEvenWhenLockedJarIsMissingFromEveryZone | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:1105 | 1 | 1 | public void AbortReleasesReservationsEvenWhenLockedJarIsMissingFromEveryZone() |
| ARouteDeliversPassJar | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:1149 | 1 | 1 | public void ARouteDeliversPassJar() |
| HelperIsDrainedAndStaysInMain | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:1165 | 1 | 1 | public void HelperIsDrainedAndStaysInMain() |
| DrainedHelperDoesNotPassMainToSecondaryGate | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:1196 | 1 | 1 | public void DrainedHelperDoesNotPassMainToSecondaryGate() |
| MultiLiquidResourceZoneCanStartAndDeliverSelectedLiquid | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:1223 | 1 | 1 | public void MultiLiquidResourceZoneCanStartAndDeliverSelectedLiquid() |
| SharedStoredLiquidDeliversBothTargets | test | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:1248 | 1 | 1 | public void SharedStoredLiquidDeliversBothTargets() |
| params | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:16 | 16 | 16 | private static OrderDemand Demand(OrderType type, params (string Shape, LiquidMark Liquid, int Count)[] items) |
| LongDemand | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:27 | 12 | 2 | private static OrderDemand LongDemand() => Demand(OrderType.B, ("长", LiquidMark.Empty, 1)); |
| TwoWaysWorld | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:29 | 11 | 2 | private static World TwoWaysWorld() |
| HappyPathDeliversAndPublishesFactsAcrossCommits | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:37 | 1 | 1 | public void HappyPathDeliversAndPublishesFactsAcrossCommits() |
| InfeasibleOrderIsRejectedBeforeAnyWrite | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:70 | 1 | 1 | public void InfeasibleOrderIsRejectedBeforeAnyWrite() |
| ApplyFaultMarksWorldAndRecordsProgress | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:87 | 1 | 1 | public void ApplyFaultMarksWorldAndRecordsProgress() |
| ParticipantRejectionBeforeMutationKeepsWorldUsable | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:118 | 1 | 1 | public void ParticipantRejectionBeforeMutationKeepsWorldUsable() |
| ObserverExceptionIsIsolatedAndCommitStaysCommitted | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:142 | 1 | 1 | public void ObserverExceptionIsIsolatedAndCommitStaysCommitted() |
| ObserverReentryIsRejectedWithoutCorruptingCommit | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:164 | 1 | 1 | public void ObserverReentryIsRejectedWithoutCorruptingCommit() |
| AbortReleasesLocksReservationsAndQueueAndWorldRemainsUsable | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:182 | 1 | 1 | public void AbortReleasesLocksReservationsAndQueueAndWorldRemainsUsable() |
| TerminalExecutionIgnoresFurtherSettlement | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:205 | 1 | 1 | public void TerminalExecutionIgnoresFurtherSettlement() |
| OnCommitted | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:230 | 13 | 7 | public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) => Commits.Add(commit); |
| OnCommitted | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:237 | 13 | 7 | public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) => |
| OnCommitted | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:249 | 13 | 7 | public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) |
| Validate | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:275 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:278 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| NewJar | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:21 | 9 | 1 | private static Jar NewJar(string shape, LiquidMark liquid = LiquidMark.Empty, Guid? id = null) => |
| CreateWorld | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:24 | 87 | 8 | private static World CreateWorld() => new(TestData.MainWorkbench(), TestData.Secondary()); |
| MainBench | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:26 | 15 | 3 | private static V3WorkbenchDefinition MainBench() => new( |
| JarIdentitySurvivesTransferAndIsExposedInResourceSnapshot | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:40 | 1 | 1 | public void JarIdentitySurvivesTransferAndIsExposedInResourceSnapshot() |
| SameTypeJarsAreDistinguishableBySnapshotIdentity | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:57 | 1 | 1 | public void SameTypeJarsAreDistinguishableBySnapshotIdentity() |
| DuplicateJarIdentityIsRejectedAndLeavesLedgerUntouched | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:70 | 1 | 1 | public void DuplicateJarIdentityIsRejectedAndLeavesLedgerUntouched() |
| JarWithoutExplicitIdentityStillGetsDistinctIdentity | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:84 | 1 | 1 | public void JarWithoutExplicitIdentityStillGetsDistinctIdentity() |
| RuntimeJarIdIsDerivedFromCoreIdentity | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:100 | 1 | 1 | public void RuntimeJarIdIsDerivedFromCoreIdentity() |
| ReusedPinnedIdentityIsRejectedWithoutCreatingSecondEntry | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:114 | 1 | 1 | public void ReusedPinnedIdentityIsRejectedWithoutCreatingSecondEntry() |
| InitialJarSeedHonoursPinnedIdentity | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:129 | 1 | 1 | public void InitialJarSeedHonoursPinnedIdentity() |
| DuplicateSeedIdentityFailsAtAssemblyTime | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:141 | 1 | 1 | public void DuplicateSeedIdentityFailsAtAssemblyTime() |
| ReplayWithPinnedIdentities | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:157 | 3 | 1 | private static Guid[] ReplayWithPinnedIdentities(Guid[] ids) |
| ReplayWithPinnedIdentitiesReproducesEveryJarIdentity | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:186 | 1 | 1 | public void ReplayWithPinnedIdentitiesReproducesEveryJarIdentity() |
| ReplayWithoutPinnedIdentitiesDriftsAndThereforeNeedsPinning | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:201 | 1 | 1 | public void ReplayWithoutPinnedIdentitiesDriftsAndThereforeNeedsPinning() |
| ReplayAuto | test | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:203 | 3 | 1 | static Guid[] ReplayAuto() |
| SingleUnitReservedLiquidTransferRejectionPreservesRemainingReservation | test | v3/tests/JarSystem.V3.Tests/LiquidReservationTransferTests.cs:11 | 1 | 1 | public void SingleUnitReservedLiquidTransferRejectionPreservesRemainingReservation() |
| ReservedLiquidTransferCannotConsumeAnotherExecutionsReservation | test | v3/tests/JarSystem.V3.Tests/LiquidReservationTransferTests.cs:44 | 1 | 1 | public void ReservedLiquidTransferCannotConsumeAnotherExecutionsReservation() |
| PartialJarGateKeepsRequestedLiquidBatchWhole | test | v3/tests/JarSystem.V3.Tests/LiquidReservationTransferTests.cs:82 | 1 | 1 | public void PartialJarGateKeepsRequestedLiquidBatchWhole() |
| RuleSpaceKeepsLargeDemandAsPerJarFactorsInsteadOfCartesianPaths | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:18 | 1 | 1 | public void RuleSpaceKeepsLargeDemandAsPerJarFactorsInsteadOfCartesianPaths( |
| RuleSpaceDoesNotDependOnCurrentJarOrBulkLiquidInventory | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:57 | 1 | 1 | public void RuleSpaceDoesNotDependOnCurrentJarOrBulkLiquidInventory() |
| RuleSpaceRemainsInventoryIndependentForEveryBuiltInTemplateAndRoute | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:91 | 1 | 1 | public void RuleSpaceRemainsInventoryIndependentForEveryBuiltInTemplateAndRoute() |
| RuleSpaceUsesConfiguredNumericTypeCatalogInsteadOfClosedShapeEnum | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:151 | 1 | 1 | public void RuleSpaceUsesConfiguredNumericTypeCatalogInsteadOfClosedShapeEnum() |
| MatcherBindsTypeAgnosticHelperDrainToAnUncataloguedNumericJarId | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:222 | 1 | 1 | public void MatcherBindsTypeAgnosticHelperDrainToAnUncataloguedNumericJarId() |
| ExecutionAcceptsConcreteSelectedPathWithoutReenumeratingRulePaths | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:259 | 1 | 1 | public void ExecutionAcceptsConcreteSelectedPathWithoutReenumeratingRulePaths() |
| ExecutionRejectsSelectedPathForDifferentOrderDemand | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:281 | 1 | 1 | public void ExecutionRejectsSelectedPathForDifferentOrderDemand() |
| InventoryMatcherAgreesWithExhaustiveOracleForRepresentativeSmallWorlds | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:303 | 1 | 1 | public void InventoryMatcherAgreesWithExhaustiveOracleForRepresentativeSmallWorlds() |
| BuildUserScenario | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:331 | 4 | 2 | private static (World World, OrderDemand Demand) BuildUserScenario() |
| BuildSharedLiquidScenario | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:344 | 4 | 2 | private static (World World, OrderDemand Demand) BuildSharedLiquidScenario() |
| BuildMainHelperToSecondaryScenario | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:358 | 6 | 3 | private static (World World, OrderDemand Demand) BuildMainHelperToSecondaryScenario() |
| BuildTwoJarSecondaryHelperCompetitionScenario | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:373 | 4 | 2 | private static (World World, OrderDemand Demand) BuildTwoJarSecondaryHelperCompetitionScenario() |
| BuildMixedLiquidAndHelperScenario | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:389 | 4 | 2 | private static (World World, OrderDemand Demand) BuildMixedLiquidAndHelperScenario() |
| WorkbenchExposesCanonicalTypeIdCatalogAlongsideLegacyShapeViews | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:407 | 1 | 1 | public void WorkbenchExposesCanonicalTypeIdCatalogAlongsideLegacyShapeViews() |
| BRouteThreeJarMatcherAgreesWithCompleteExhaustiveOracle | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:447 | 1 | 1 | public void BRouteThreeJarMatcherAgreesWithCompleteExhaustiveOracle() |
| BRouteFourJarMatcherAgreesWithCompleteExhaustiveOracle | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:525 | 1 | 1 | public void BRouteFourJarMatcherAgreesWithCompleteExhaustiveOracle() |
| MatcherHandlesEveryBuiltInTemplateAndTenJarStressWithDirectFinalBenchStock | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:610 | 1 | 1 | public void MatcherHandlesEveryBuiltInTemplateAndTenJarStressWithDirectFinalBenchStock() |
| ExecutionRejectsPathOutsideCurrentWorkbenchRuleSpace | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:661 | 1 | 1 | public void ExecutionRejectsPathOutsideCurrentWorkbenchRuleSpace() |
| DefaultExecutionEntryPointUsesMatcherForTenJarOrder | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityRuleSpaceTests.cs:690 | 1 | 1 | public void DefaultExecutionEntryPointUsesMatcherForTenJarOrder() |
| BuiltInTemplatesStayWithinTheTenJarStressBound | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:14 | 1 | 1 | public void BuiltInTemplatesStayWithinTheTenJarStressBound() |
| LargeTemplatesExposeTheEnumerationCeilingWithoutClaimingCompleteness | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:27 | 1 | 1 | public void LargeTemplatesExposeTheEnumerationCeilingWithoutClaimingCompleteness(string templateId, OrderType type) |
| FactorizedMatcherPredictedCostEqualsConcretePlanAndCompletedExecutionCost | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:45 | 1 | 1 | public void FactorizedMatcherPredictedCostEqualsConcretePlanAndCompletedExecutionCost() |
| FactorizedMatcherMatchesCompleteOracleAcrossDeterministicInventoryVariants | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:83 | 1 | 1 | public void FactorizedMatcherMatchesCompleteOracleAcrossDeterministicInventoryVariants() |
| FactorizedMatcherMatchesOracleForThreeJarAOrdersAcrossInventoryVariants | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:154 | 1 | 1 | public void FactorizedMatcherMatchesOracleForThreeJarAOrdersAcrossInventoryVariants() |
| QuantitySolverMatchesLegacyAndCompleteOracleForThreeJarBOrders | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:225 | 1 | 1 | public void QuantitySolverMatchesLegacyAndCompleteOracleForThreeJarBOrders() |
| AllBuiltInTemplatesMatchFromFinalWorkbenchAcrossBothRoutesAndBenchCapacities | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:293 | 1 | 1 | public void AllBuiltInTemplatesMatchFromFinalWorkbenchAcrossBothRoutesAndBenchCapacities() |
| AddRandomJars | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:350 | 13 | 2 | private static void AddRandomJars( |
| NineJarTemplateSearchStaysBelowEnumerationCeilingWithManyAlternativeSources | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:367 | 1 | 1 | public void NineJarTemplateSearchStaysBelowEnumerationCeilingWithManyAlternativeSources(OrderType type) |
| MatcherPrunesDemandGroupWhenDistinctAvailableSourcesAreInsufficient | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:408 | 1 | 1 | public void MatcherPrunesDemandGroupWhenDistinctAvailableSourcesAreInsufficient() |
| SharedInventoryMatchingKeepsLaterUniqueSourceKeysAfterAnAbundantSource | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:427 | 1 | 1 | public void SharedInventoryMatchingKeepsLaterUniqueSourceKeysAfterAnAbundantSource() |
| MatcherPrunesWhenDistinctDemandGroupsCompeteForTheSamePhysicalSourceJar | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:450 | 1 | 1 | public void MatcherPrunesWhenDistinctDemandGroupsCompeteForTheSamePhysicalSourceJar() |
| LiquidSchedulerIsCompleteForEveryOperationMultisetUpToTen | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:475 | 1 | 1 | public void LiquidSchedulerIsCompleteForEveryOperationMultisetUpToTen() |
| BuildUserScenario | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:533 | 4 | 2 | private static (World World, OrderDemand Demand) BuildUserScenario() |
| BuildSharedLiquidScenario | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:544 | 4 | 2 | private static (World World, OrderDemand Demand) BuildSharedLiquidScenario() |
| BuildMainHelperToSecondaryScenario | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:556 | 6 | 3 | private static (World World, OrderDemand Demand) BuildMainHelperToSecondaryScenario() |
| BuildTwoJarSecondaryHelperCompetitionScenario | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:568 | 4 | 2 | private static (World World, OrderDemand Demand) BuildTwoJarSecondaryHelperCompetitionScenario() |
| BuildMixedLiquidAndHelperScenario | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:582 | 4 | 2 | private static (World World, OrderDemand Demand) BuildMixedLiquidAndHelperScenario() |
| ReferenceCanSchedule | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:598 | 2 | 1 | private static bool ReferenceCanSchedule( |
| Demand | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:626 | 141 | 16 | private static OrderDemand Demand( |
| MatcherSchedulesHelperDrainBeforeDemandFillWhenWorkbenchStartsWithoutLiquid | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:636 | 1 | 1 | public void MatcherSchedulesHelperDrainBeforeDemandFillWhenWorkbenchStartsWithoutLiquid() |
| LiquidSchedulerAppliesDrainTransitionBeforeBlockedFillTransition | test | v3/tests/JarSystem.V3.Tests/ModelFeasibilityValidationTests.cs:674 | 1 | 1 | public void LiquidSchedulerAppliesDrainTransitionBeforeBlockedFillTransition() |
| RandomSmallWorldsAgreeOnFeasibilityAndCost | test | v3/tests/JarSystem.V3.Tests/ModelParityTests.cs:18 | 1 | 1 | public void RandomSmallWorldsAgreeOnFeasibilityAndCost() |
| RandomWorld | test | v3/tests/JarSystem.V3.Tests/ModelParityTests.cs:53 | 2 | 1 | private static World RandomWorld(Random rng) |
| AddRandomJars | test | v3/tests/JarSystem.V3.Tests/ModelParityTests.cs:100 | 13 | 2 | private static void AddRandomJars(Zone zone, Random rng, int max) |
| RandomDemand | test | v3/tests/JarSystem.V3.Tests/ModelParityTests.cs:111 | 2 | 1 | private static OrderDemand RandomDemand(Random rng, World world) |
| PickDistinct | test | v3/tests/JarSystem.V3.Tests/ModelParityTests.cs:133 | 3 | 1 | private static string[] PickDistinct(string[] shapes, int count) => |
| PickExtra | test | v3/tests/JarSystem.V3.Tests/ModelParityTests.cs:136 | 3 | 1 | private static string[] PickExtra(string[] shapes, string[] main, int count) |
| Describe | test | v3/tests/JarSystem.V3.Tests/ModelParityTests.cs:142 | 13 | 5 | private static string Describe(World world, OrderDemand demand) |
| GateActionCostCountsEveryLiquidUnit | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:13 | 1 | 1 | public void GateActionCostCountsEveryLiquidUnit() |
| UserExampleSelectsAReversePathWithPredictedCostFive | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:27 | 1 | 1 | public void UserExampleSelectsAReversePathWithPredictedCostFive() |
| AOrderCanBeSatisfiedByOneMainWorkbenchReshape | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:49 | 1 | 1 | public void AOrderCanBeSatisfiedByOneMainWorkbenchReshape() |
| OneJarCannotBeReshapedAndThenFilledAcrossTwoWorkbenches | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:64 | 1 | 1 | public void OneJarCannotBeReshapedAndThenFilledAcrossTwoWorkbenches() |
| OrderExceedingFinalWorkbenchCapacityHasNoRulePath | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:77 | 1 | 1 | public void OrderExceedingFinalWorkbenchCapacityHasNoRulePath() |
| BOrderCanBypassSmallerMainCapacityWhenAllRequiredJarsStartAtSecondary | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:89 | 1 | 1 | public void BOrderCanBypassSmallerMainCapacityWhenAllRequiredJarsStartAtSecondary() |
| LockedJarInTargetWorkbenchOccupiesCapacityButCannotSatisfyPath | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:106 | 1 | 1 | public void LockedJarInTargetWorkbenchOccupiesCapacityButCannotSatisfyPath() |
| ReservedLiquidCountsAsOccupancyButNotUsableStockInExecutionSnapshot | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:127 | 1 | 1 | public void ReservedLiquidCountsAsOccupancyButNotUsableStockInExecutionSnapshot() |
| MainHelperDrainCanSupplyLiquidToSecondaryWorkbench | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:141 | 1 | 1 | public void MainHelperDrainCanSupplyLiquidToSecondaryWorkbench() |
| BRouteMatcherDoesNotReuseOneJarAcrossTwoDistinctDemandGroups | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:167 | 1 | 1 | public void BRouteMatcherDoesNotReuseOneJarAcrossTwoDistinctDemandGroups() |
| SecondaryLocalHelperDrainCanSupplyFinalWorkbenchFill | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:202 | 1 | 1 | public void SecondaryLocalHelperDrainCanSupplyFinalWorkbenchFill() |
| SharedStoredAndBulkLiquidPredictedCostIsSeven | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:246 | 1 | 1 | public void SharedStoredAndBulkLiquidPredictedCostIsSeven() |
| RulePathSetDoesNotChangeWhenWorldInventoryChanges | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:270 | 1 | 1 | public void RulePathSetDoesNotChangeWhenWorldInventoryChanges() |
| Demand | test | v3/tests/JarSystem.V3.Tests/ModelPlannerTests.cs:287 | 141 | 16 | private static OrderDemand Demand( |
| Demand | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:13 | 141 | 16 | private static OrderDemand Demand( |
| UserExample | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:26 | 12 | 2 | private static (World World, OrderDemand Order, Jar Produced, Jar Passed) UserExample() |
| UserExampleReadoutIsFeasible | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:38 | 1 | 1 | public void UserExampleReadoutIsFeasible() |
| InfeasibleOrderHasReasons | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:53 | 1 | 1 | public void InfeasibleOrderHasReasons() |
| OrderBeyondLastCapacityCannotFit | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:69 | 1 | 1 | public void OrderBeyondLastCapacityCannotFit() |
| RunTickRecordsFeasibilityEvents | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:93 | 1 | 1 | public void RunTickRecordsFeasibilityEvents() |
| FulfillMarksOrder | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:116 | 1 | 1 | public void FulfillMarksOrder() |
| AbortMarksOrder | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:132 | 1 | 1 | public void AbortMarksOrder() |
| MonitorDoesNotMutateWorld | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:148 | 1 | 1 | public void MonitorDoesNotMutateWorld() |
| CachesRulePathsAcrossInventoryChanges | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:163 | 1 | 1 | public void CachesRulePathsAcrossInventoryChanges() |
| InventoryChangesDoNotRecomputeRulePaths | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:181 | 1 | 1 | public void InventoryChangesDoNotRecomputeRulePaths() |
| RulePathSetIsIndependentOfCurrentJarAndLiquidStocks | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:203 | 1 | 1 | public void RulePathSetIsIndependentOfCurrentJarAndLiquidStocks() |
| FinalWorkbenchCapacityIsAStockIndependentHardLimit | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:225 | 1 | 1 | public void FinalWorkbenchCapacityIsAStockIndependentHardLimit() |
| SnapshotCarriesTickAndReadouts | test | v3/tests/JarSystem.V3.Tests/MonitorTests.cs:242 | 1 | 1 | public void SnapshotCarriesTickAndReadouts() |
| MainBench | test | v3/tests/JarSystem.V3.Tests/ObservationStreamTests.cs:18 | 15 | 3 | private static V3WorkbenchDefinition MainBench() => new( |
| OrderOneRound | test | v3/tests/JarSystem.V3.Tests/ObservationStreamTests.cs:29 | 3 | 1 | private static V3OrderRequest OrderOneRound() => |
| CommitStreamIsMonotonicAndCarriesZoneFacts | test | v3/tests/JarSystem.V3.Tests/ObservationStreamTests.cs:33 | 1 | 1 | public void CommitStreamIsMonotonicAndCarriesZoneFacts() |
| CommitStreamCanBePulledIncrementally | test | v3/tests/JarSystem.V3.Tests/ObservationStreamTests.cs:54 | 1 | 1 | public void CommitStreamCanBePulledIncrementally() |
| ExecutionEventsExposeSequenceAndDeliveredJarIdentity | test | v3/tests/JarSystem.V3.Tests/ObservationStreamTests.cs:68 | 1 | 1 | public void ExecutionEventsExposeSequenceAndDeliveredJarIdentity() |
| DeliveredCommitReleasesEveryExecutionLock | test | v3/tests/JarSystem.V3.Tests/ObservationStreamTests.cs:95 | 1 | 1 | public void DeliveredCommitReleasesEveryExecutionLock() |
| ResourceZoneSnapshotKeepsEachLiquidSeparately | test | v3/tests/JarSystem.V3.Tests/ObservationStreamTests.cs:119 | 1 | 1 | public void ResourceZoneSnapshotKeepsEachLiquidSeparately() |
| CommitRecordsExposeWorkbenchQueueEntries | test | v3/tests/JarSystem.V3.Tests/ObservationStreamTests.cs:134 | 1 | 1 | public void CommitRecordsExposeWorkbenchQueueEntries() |
| BuiltInTemplatesHaveExpectedProfile | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:19 | 1 | 1 | public void BuiltInTemplatesHaveExpectedProfile( |
| TemplateIdsAreUnique | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:40 | 1 | 1 | public void TemplateIdsAreUnique() |
| BuiltInTemplatesCoverEveryTierAndPolarityCombination | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:48 | 1 | 1 | public void BuiltInTemplatesCoverEveryTierAndPolarityCombination() |
| FilledJarsDecideShapeEvenWhenEmptyJarsTieTotal | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:73 | 1 | 1 | public void FilledJarsDecideShapeEvenWhenEmptyJarsTieTotal() |
| TieBreakUsesDemandSequenceNotShapeName | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:83 | 1 | 1 | public void TieBreakUsesDemandSequenceNotShapeName() |
| NeutralOrderUsesAllJarsForShape | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:97 | 1 | 1 | public void NeutralOrderUsesAllJarsForShape() |
| EmptyAndFilledJarsCanCoexist | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:111 | 1 | 1 | public void EmptyAndFilledJarsCanCoexist() |
| EmptyDemandIsRejected | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:126 | 1 | 1 | public void EmptyDemandIsRejected() |
| NonPositiveCountIsRejected | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:133 | 1 | 1 | public void NonPositiveCountIsRejected() |
| DuplicateShapeLiquidLineIsRejected | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:141 | 1 | 1 | public void DuplicateShapeLiquidLineIsRejected() |
| MixedYinAndYangIsRejected | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:153 | 1 | 1 | public void MixedYinAndYangIsRejected() |
| RuntimeOrderDemandRejectsMixedYinAndYang | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:165 | 1 | 1 | public void RuntimeOrderDemandRejectsMixedYinAndYang() |
| UnknownShapeNameCannotBecomeAShapeId | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:180 | 1 | 1 | public void UnknownShapeNameCannotBecomeAShapeId() |
| TotalAboveNineIsRejected | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:187 | 1 | 1 | public void TotalAboveNineIsRejected() |
| DeclaredTotalMismatchIsRejected | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:200 | 1 | 1 | public void DeclaredTotalMismatchIsRejected() |
| DeclaredTierMismatchIsRejected | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:208 | 1 | 1 | public void DeclaredTierMismatchIsRejected() |
| DeclaredShapeMismatchIsRejected | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:216 | 1 | 1 | public void DeclaredShapeMismatchIsRejected() |
| DeclaredShapeOutsideEnumIsRejected | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:224 | 1 | 1 | public void DeclaredShapeOutsideEnumIsRejected() |
| DeclaredLiquidMismatchIsRejected | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:232 | 1 | 1 | public void DeclaredLiquidMismatchIsRejected() |
| DeclaredPolarityMismatchIsRejected | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:240 | 1 | 1 | public void DeclaredPolarityMismatchIsRejected() |
| IngestAcceptsValidTemplateAndRejectsInvalidOne | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:248 | 1 | 1 | public void IngestAcceptsValidTemplateAndRejectsInvalidOne() |
| CreateComputesAllDerivedFields | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:259 | 1 | 1 | public void CreateComputesAllDerivedFields() |
| ToDemandKeepsTypeAndAggregatesCounts | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:284 | 1 | 1 | public void ToDemandKeepsTypeAndAggregatesCounts() |
| TierBoundariesAreMapped | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:302 | 1 | 1 | public void TierBoundariesAreMapped(int total, OrderTier expected) |
| TierOutsideRangeThrows | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:310 | 1 | 1 | public void TierOutsideRangeThrows(int total) |
| BuiltInShapeNamesNormalizeToDistinctEnumIdentities | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:317 | 1 | 1 | public void BuiltInShapeNamesNormalizeToDistinctEnumIdentities() |
| ShapeNamesAreTheFourEnumeration | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:329 | 1 | 1 | public void ShapeNamesAreTheFourEnumeration() |
| NumericJarTypeIdsAreOpenEndedAndDoNotDependOnShapeNames | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:338 | 1 | 1 | public void NumericJarTypeIdsAreOpenEndedAndDoNotDependOnShapeNames() |
| JarTypeUsesJarTypeIdAsCanonicalIdentityAndKeepsLegacyShapeProjection | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:359 | 1 | 1 | public void JarTypeUsesJarTypeIdAsCanonicalIdentityAndKeepsLegacyShapeProjection() |
| SameNumericTypeIdKeepsEmptyYinAndYangJarStatesDistinct | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:378 | 1 | 1 | public void SameNumericTypeIdKeepsEmptyYinAndYangJarStatesDistinct() |
| SinglePass | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:404 | 2 | 1 | private static IEnumerable<OrderDemandLine> SinglePass(IEnumerable<OrderDemandLine> lines) |
| Line | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:412 | 64 | 3 | private static OrderDemandLine Line(string shape, LiquidMark liquid, int count) => |
| LiquidName | test | v3/tests/JarSystem.V3.Tests/OrderLibraryTests.cs:415 | 10 | 3 | private static string LiquidName(LiquidMark liquid) => OrderLibrary.LiquidName(liquid); |
| MapsOrderWithoutExecution | test | v3/tests/JarSystem.V3.Tests/OrderStatusTests.cs:9 | 1 | 1 | public void MapsOrderWithoutExecution() |
| MapsExecutionLifecycle | test | v3/tests/JarSystem.V3.Tests/OrderStatusTests.cs:19 | 1 | 1 | public void MapsExecutionLifecycle() |
| MainWorkbench | test | v3/tests/JarSystem.V3.Tests/ReplayDeterminismTests.cs:16 | 215 | 38 | private static V3WorkbenchDefinition MainWorkbench() => new( |
| SecondaryWorkbench | test | v3/tests/JarSystem.V3.Tests/ReplayDeterminismTests.cs:25 | 2 | 1 | private static V3WorkbenchDefinition SecondaryWorkbench() => new( |
| RunScript | test | v3/tests/JarSystem.V3.Tests/ReplayDeterminismTests.cs:35 | 2 | 1 | private static void RunScript(V3WorldSession session) |
| ReplayOfSameCommandSequenceProducesEquivalentRuleState | test | v3/tests/JarSystem.V3.Tests/ReplayDeterminismTests.cs:62 | 1 | 1 | public void ReplayOfSameCommandSequenceProducesEquivalentRuleState() |
| ReplayAcrossSessionRebuildMatchesOriginalRun | test | v3/tests/JarSystem.V3.Tests/ReplayDeterminismTests.cs:72 | 1 | 1 | public void ReplayAcrossSessionRebuildMatchesOriginalRun() |
| AdvancingTimeDoesNotChangeRuleResources | test | v3/tests/JarSystem.V3.Tests/ReplayDeterminismTests.cs:85 | 1 | 1 | public void AdvancingTimeDoesNotChangeRuleResources() |
| RunOnce | test | v3/tests/JarSystem.V3.Tests/ReplayDeterminismTests.cs:97 | 9 | 2 | private static (V3WorldSession Session, NormalizedState RuleState) RunOnce() |
| Normalize | test | v3/tests/JarSystem.V3.Tests/ReplayDeterminismTests.cs:105 | 4 | 1 | private static NormalizedState Normalize(V3WorldSnapshot snapshot) |
| AssertSameRuleState | test | v3/tests/JarSystem.V3.Tests/ReplayDeterminismTests.cs:137 | 4 | 1 | private static void AssertSameRuleState(NormalizedState expected, NormalizedState actual) |
| DefaultJarProducersUseTheActiveWorldShapeCatalog | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:11 | 1 | 1 | public void DefaultJarProducersUseTheActiveWorldShapeCatalog() |
| CustomCatalogProducersDeliverJarTypesAcceptedByTheActiveWorld | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:30 | 1 | 1 | public void CustomCatalogProducersDeliverJarTypesAcceptedByTheActiveWorld() |
| ProducersCanBeCreatedConfiguredAndDeletedWhenBufferIsEmpty | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:57 | 1 | 1 | public void ProducersCanBeCreatedConfiguredAndDeletedWhenBufferIsEmpty() |
| ProducerCannotChangeResourceTypeOrBeDeletedWhileOldProductsRemainBuffered | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:82 | 1 | 1 | public void ProducerCannotChangeResourceTypeOrBeDeletedWhileOldProductsRemainBuffered() |
| MissingProducerHasAStableNotFoundExceptionForEveryMutationEntryPoint | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:111 | 1 | 1 | public void MissingProducerHasAStableNotFoundExceptionForEveryMutationEntryPoint() |
| UpdatingJarProducerRejectsUndefinedLiquidEnumValues | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:127 | 1 | 1 | public void UpdatingJarProducerRejectsUndefinedLiquidEnumValues() |
| ProducerRejectsShapesOutsideTheActiveCatalog | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:150 | 1 | 1 | public void ProducerRejectsShapesOutsideTheActiveCatalog() |
| ProducerRatesUseIntegerAccumulationAndDeliverThroughRuntime | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:160 | 1 | 1 | public void ProducerRatesUseIntegerAccumulationAndDeliverThroughRuntime() |
| RateChangePreservesNormalizedAccumulatorProgress | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:187 | 1 | 1 | public void RateChangePreservesNormalizedAccumulatorProgress() |
| ProducerAccumulatorUsesWideIntermediateForLargeValidRates | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:207 | 1 | 1 | public void ProducerAccumulatorUsesWideIntermediateForLargeValidRates() |
| ProducerReportsBackpressureWhenProductionExceedsBufferThroughput | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:233 | 1 | 1 | public void ProducerReportsBackpressureWhenProductionExceedsBufferThroughput() |
| SchedulerTicksDoNotAdvanceSupplyProduction | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:255 | 1 | 1 | public void SchedulerTicksDoNotAdvanceSupplyProduction() |
| PausedProducerDoesNotAccumulateAndJarIdentitiesRemainUnique | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:267 | 1 | 1 | public void PausedProducerDoesNotAccumulateAndJarIdentitiesRemainUnique() |
| SourceLedgerSeparatesInitialProducerAndManualInjectionCounts | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:296 | 1 | 1 | public void SourceLedgerSeparatesInitialProducerAndManualInjectionCounts() |
| SupplyCycleDoesNotAdvanceSchedulerButCombinedCycleDoes | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:337 | 1 | 1 | public void SupplyCycleDoesNotAdvanceSchedulerButCombinedCycleDoes() |
| SourceLedgerKeepsProducerDeliveryUnderOriginalTypeAfterProducerTypeChanges | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:351 | 1 | 1 | public void SourceLedgerKeepsProducerDeliveryUnderOriginalTypeAfterProducerTypeChanges() |
| SourceLedgerKeepsProducerDeliveryAfterProducerIsDeleted | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:366 | 1 | 1 | public void SourceLedgerKeepsProducerDeliveryAfterProducerIsDeleted() |
| SetRateAndUpdateProducerPreserveTheSameNormalizedAccumulatorProgress | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:380 | 1 | 1 | public void SetRateAndUpdateProducerPreserveTheSameNormalizedAccumulatorProgress() |
| SourceLedgerCountsBootstrapResourceJarsAsInitialStock | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:405 | 1 | 1 | public void SourceLedgerCountsBootstrapResourceJarsAsInitialStock() |
| V3JarType | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:411 | 88 | 15 | new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty)), |
| V3JarType | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:412 | 88 | 15 | new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty)), |
| V3JarType | test | v3/tests/JarSystem.V3.Tests/ResourceSupplyEngineTests.cs:413 | 88 | 15 | new V3InitialJar(V3Zone.Resource, new V3JarType("方", V3Liquid.Yin)) |
| SessionAppliesResourceJarCapacityFromBootstrapOptions | test | v3/tests/JarSystem.V3.Tests/ResourceZoneBootstrapOptionsTests.cs:10 | 1 | 1 | public void SessionAppliesResourceJarCapacityFromBootstrapOptions() |
| SessionAppliesResourceLiquidCapacityAndAcceptedLiquidSet | test | v3/tests/JarSystem.V3.Tests/ResourceZoneBootstrapOptionsTests.cs:33 | 1 | 1 | public void SessionAppliesResourceLiquidCapacityAndAcceptedLiquidSet() |
| ResourceZoneBootstrapDefaultsRemainUnboundedAndAcceptBothLiquidMarks | test | v3/tests/JarSystem.V3.Tests/ResourceZoneBootstrapOptionsTests.cs:63 | 1 | 1 | public void ResourceZoneBootstrapDefaultsRemainUnboundedAndAcceptBothLiquidMarks() |
| DetachedMain | test | v3/tests/JarSystem.V3.Tests/SchedulerSlotTests.cs:10 | 13 | 4 | private static World DetachedMain(int storedLiquidCount = 1) |
| TickOnEmptySlotDoesNotPumpOrThrow | test | v3/tests/JarSystem.V3.Tests/SchedulerSlotTests.cs:19 | 1 | 1 | public void TickOnEmptySlotDoesNotPumpOrThrow() |
| AttachedWorkbenchQueueIsPumpedByTick | test | v3/tests/JarSystem.V3.Tests/SchedulerSlotTests.cs:31 | 1 | 1 | public void AttachedWorkbenchQueueIsPumpedByTick() |
| CustomShapeCatalogMapsNamesToStableCoreIdsAndBack | test | v3/tests/JarSystem.V3.Tests/ShapeCatalogTests.cs:10 | 1 | 1 | public void CustomShapeCatalogMapsNamesToStableCoreIdsAndBack() |
| V3JarType | test | v3/tests/JarSystem.V3.Tests/ShapeCatalogTests.cs:20 | 88 | 15 | new V3InitialJar(V3Zone.Resource, new V3JarType("六边形", V3Liquid.Empty)), |
| V3JarType | test | v3/tests/JarSystem.V3.Tests/ShapeCatalogTests.cs:21 | 88 | 15 | new V3InitialJar(V3Zone.Resource, new V3JarType("星形", V3Liquid.Yin)), |
| WorkbenchDefinitionsResolveCustomShapeNamesThroughCatalog | test | v3/tests/JarSystem.V3.Tests/ShapeCatalogTests.cs:33 | 1 | 1 | public void WorkbenchDefinitionsResolveCustomShapeNamesThroughCatalog() |
| UnknownShapeNamesAreRejectedInsteadOfSilentlyCreatingIds | test | v3/tests/JarSystem.V3.Tests/ShapeCatalogTests.cs:45 | 1 | 1 | public void UnknownShapeNamesAreRejectedInsteadOfSilentlyCreatingIds() |
| ShapeCatalogRejectsDuplicateIdsAndNames | test | v3/tests/JarSystem.V3.Tests/ShapeCatalogTests.cs:60 | 1 | 1 | public void ShapeCatalogRejectsDuplicateIdsAndNames() |
| DefaultShapeCatalogPreservesBuiltInNamesAndIds | test | v3/tests/JarSystem.V3.Tests/ShapeCatalogTests.cs:78 | 1 | 1 | public void DefaultShapeCatalogPreservesBuiltInNamesAndIds() |
| DetachedMain | test | v3/tests/JarSystem.V3.Tests/SlotFactTests.cs:9 | 13 | 4 | private static World DetachedMain() |
| AttachCommitCarriesAttachedFactAndChangedZone | test | v3/tests/JarSystem.V3.Tests/SlotFactTests.cs:18 | 1 | 1 | public void AttachCommitCarriesAttachedFactAndChangedZone() |
| DetachCommitCarriesDetachedFactAndChangedZone | test | v3/tests/JarSystem.V3.Tests/SlotFactTests.cs:40 | 1 | 1 | public void DetachCommitCarriesDetachedFactAndChangedZone() |
| ReplacementRunsAsTwoIndependentCommits | test | v3/tests/JarSystem.V3.Tests/SlotFactTests.cs:59 | 1 | 1 | public void ReplacementRunsAsTwoIndependentCommits() |
| RejectedAttachProducesNoFactOrVersionChange | test | v3/tests/JarSystem.V3.Tests/SlotFactTests.cs:76 | 1 | 1 | public void RejectedAttachProducesNoFactOrVersionChange() |
| DetachedMain | test | v3/tests/JarSystem.V3.Tests/SlotModelTests.cs:13 | 13 | 4 | private static World DetachedMain() |
| DetachedSecondary | test | v3/tests/JarSystem.V3.Tests/SlotModelTests.cs:21 | 7 | 2 | private static World DetachedSecondary() |
| params | test | v3/tests/JarSystem.V3.Tests/SlotModelTests.cs:29 | 16 | 16 | private static OrderDemand Demand(OrderType type, params (string Shape, LiquidMark Liquid, int Count)[] lines) => |
| ShapeId | test | v3/tests/JarSystem.V3.Tests/SlotModelTests.cs:32 | 63 | 12 | new JarType(new ShapeId(line.Shape), line.Liquid), |
| ModelWorldFromEmptySlotHasNullBenchAndZeroCapacity | test | v3/tests/JarSystem.V3.Tests/SlotModelTests.cs:36 | 1 | 1 | public void ModelWorldFromEmptySlotHasNullBenchAndZeroCapacity() |
| PlannerRejectsRouteAWhenMainSlotIsEmpty | test | v3/tests/JarSystem.V3.Tests/SlotModelTests.cs:50 | 1 | 1 | public void PlannerRejectsRouteAWhenMainSlotIsEmpty() |
| PlannerRejectsRouteBWhenSecondarySlotIsEmpty | test | v3/tests/JarSystem.V3.Tests/SlotModelTests.cs:61 | 1 | 1 | public void PlannerRejectsRouteBWhenSecondarySlotIsEmpty() |
| PlannerStillSolvesRouteAWhenSecondarySlotIsEmpty | test | v3/tests/JarSystem.V3.Tests/SlotModelTests.cs:72 | 1 | 1 | public void PlannerStillSolvesRouteAWhenSecondarySlotIsEmpty() |
| MonitorExplainsEmptyMainSlot | test | v3/tests/JarSystem.V3.Tests/SlotModelTests.cs:83 | 1 | 1 | public void MonitorExplainsEmptyMainSlot() |
| MonitorExplainsEmptySecondarySlotForRouteB | test | v3/tests/JarSystem.V3.Tests/SlotModelTests.cs:96 | 1 | 1 | public void MonitorExplainsEmptySecondarySlotForRouteB() |
| CompareLegacyAndQuantitySolverAcrossRepresentativeScenarios | test | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:22 | 1 | 1 | public void CompareLegacyAndQuantitySolverAcrossRepresentativeScenarios() |
| Measure | test | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:37 | 2 | 1 | private void Measure((string Name, World World, OrderDemand Demand) scenario) |
| MeasureLegacy | test | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:105 | 3 | 1 | private static ModelFeasibilityPath? MeasureLegacy( |
| MeasureQuantity | test | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:122 | 3 | 1 | private static ModelFeasibilityPath? MeasureQuantity( |
| AssertEquivalent | test | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:139 | 2 | 1 | private static void AssertEquivalent( |
| MedianMilliseconds | test | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:150 | 3 | 1 | private static double MedianMilliseconds(long[] timestampSamples) |
| BuildNineJarScenario | test | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:160 | 3 | 1 | private static (string Name, World World, OrderDemand Demand) BuildNineJarScenario(OrderType type) |
| BuildHelperDrainFillScenario | test | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:202 | 2 | 1 | private static (string Name, World World, OrderDemand Demand) BuildHelperDrainFillScenario() |
| BuildMainHelperToSecondaryScenario | test | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:217 | 6 | 3 | private static (string Name, World World, OrderDemand Demand) BuildMainHelperToSecondaryScenario() |
| BuildMixedLiquidScenario | test | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:234 | 2 | 1 | private static (string Name, World World, OrderDemand Demand) BuildMixedLiquidScenario() |
| Shape | test | v3/tests/JarSystem.V3.Tests/TestData.cs:7 | 145 | 28 | public static ShapeId Shape(string value) => new(value); |
| MainWorkbench | test | v3/tests/JarSystem.V3.Tests/TestData.cs:9 | 215 | 38 | public static Workbench MainWorkbench( |
| Secondary | test | v3/tests/JarSystem.V3.Tests/TestData.cs:23 | 178 | 38 | public static Workbench Secondary( |
| Jar | test | v3/tests/JarSystem.V3.Tests/TestData.cs:37 | 369 | 40 | public static Jar Jar(string shape, LiquidMark liquid = LiquidMark.Empty) => |
| Workbench | test | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:13 | 83 | 19 | private static V3WorkbenchDefinition Workbench() => new( |
| ErrorMappingCoversRepresentativeRejections | test | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:27 | 1 | 1 | public void ErrorMappingCoversRepresentativeRejections() |
| WorkbenchTargetCapacityRejectionMapsToCapacity | test | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:71 | 1 | 1 | public void WorkbenchTargetCapacityRejectionMapsToCapacity() |
| JarHandlesAreUniqueAndRemainStableAcrossCommands | test | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:105 | 1 | 1 | public void JarHandlesAreUniqueAndRemainStableAcrossCommands() |
| ExecutionHandleRemainsQueryableAfterDelivery | test | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:129 | 1 | 1 | public void ExecutionHandleRemainsQueryableAfterDelivery() |
| DetachedSlotAddressRejectsThenReattachRestoresAddressability | test | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:153 | 1 | 1 | public void DetachedSlotAddressRejectsThenReattachRestoresAddressability() |
| EverySuccessfulWriteCommandNotifiesExactlyOnce | test | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:181 | 1 | 1 | public void EverySuccessfulWriteCommandNotifiesExactlyOnce() |
| RunUntilIdleNotifiesOncePerRun | test | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:235 | 1 | 1 | public void RunUntilIdleNotifiesOncePerRun() |
| AdvanceTicksReturnsExactTicksAndCountsSchedulerTickMonotonically | test | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:260 | 1 | 1 | public void AdvanceTicksReturnsExactTicksAndCountsSchedulerTickMonotonically() |
| RegisterOneJar | test | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:275 | 3 | 1 | private static V3JarId RegisterOneJar(V3WorldSession session) |
| StartOrder | test | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:281 | 38 | 12 | private static V3CommandResult StartOrder(V3WorldSession session, Dictionary<V3JarType, int> counts) => |
| Workbench | test | v3/tests/JarSystem.V3.Tests/V3JarIdentityFailureMatrixTests.cs:11 | 83 | 19 | private static V3WorkbenchDefinition Workbench() => new( |
| RejectedAddRemoveAndTransferCommandsLeaveBothActiveIndexesUnchanged | test | v3/tests/JarSystem.V3.Tests/V3JarIdentityFailureMatrixTests.cs:21 | 1 | 1 | public void RejectedAddRemoveAndTransferCommandsLeaveBothActiveIndexesUnchanged() |
| AssertActiveIndexes | test | v3/tests/JarSystem.V3.Tests/V3JarIdentityFailureMatrixTests.cs:88 | 8 | 1 | private static void AssertActiveIndexes( |
| AssertJarLocation | test | v3/tests/JarSystem.V3.Tests/V3JarIdentityFailureMatrixTests.cs:111 | 5 | 1 | private static void AssertJarLocation(V3WorldSession session, V3Zone zone, V3JarId jarId) |
| ContractsAssemblyDoesNotReferenceCore | test | v3/tests/JarSystem.V3.Tests/V3PublicApiBoundaryTests.cs:11 | 1 | 1 | public void ContractsAssemblyDoesNotReferenceCore() |
| PublicRuntimeAndContractsSignaturesDoNotExposeCoreTypes | test | v3/tests/JarSystem.V3.Tests/V3PublicApiBoundaryTests.cs:21 | 1 | 1 | public void PublicRuntimeAndContractsSignaturesDoNotExposeCoreTypes() |
| CollectPublicSurface | test | v3/tests/JarSystem.V3.Tests/V3PublicApiBoundaryTests.cs:32 | 3 | 1 | private static void CollectPublicSurface(Assembly assembly, HashSet<Type> collected) |
| AddType | test | v3/tests/JarSystem.V3.Tests/V3PublicApiBoundaryTests.cs:72 | 11 | 1 | private static void AddType(Type? type, HashSet<Type> collected) |
| Workbench | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:10 | 83 | 19 | private static V3WorkbenchDefinition Workbench() => new( |
| Validate | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:23 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:26 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| Validate | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:37 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:40 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| Validate | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:51 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:54 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| WorldCreationRejectsDuplicateWorkbenchIdentityAsInvalidConfiguration | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:62 | 1 | 1 | public void WorldCreationRejectsDuplicateWorkbenchIdentityAsInvalidConfiguration() |
| SessionCreatesSealedWorldAndStableFourZoneSnapshot | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:77 | 1 | 1 | public void SessionCreatesSealedWorldAndStableFourZoneSnapshot() |
| RepeatedMultiTypeOrderPreviewsUseTheSameUnreservedInventory | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:92 | 1 | 1 | public void RepeatedMultiTypeOrderPreviewsUseTheSameUnreservedInventory() |
| MultiShapeWorkbench | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:94 | 3 | 1 | static V3WorkbenchDefinition MultiShapeWorkbench() => new( |
| V3JarType | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:108 | 88 | 15 | new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty)), |
| V3JarType | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:109 | 88 | 15 | new V3InitialJar(V3Zone.Resource, new V3JarType("方", V3Liquid.Empty)), |
| ContinuousExternalGenerationYieldsUniqueStableIdsInSnapshots | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:136 | 1 | 1 | public void ContinuousExternalGenerationYieldsUniqueStableIdsInSnapshots() |
| PinnedIdentityReplayIsOrderStable | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:166 | 1 | 1 | public void PinnedIdentityReplayIsOrderStable() |
| AddJarRuntimeIdentityCollisionIsRejectedBeforeCoreMutation | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:193 | 1 | 1 | public void AddJarRuntimeIdentityCollisionIsRejectedBeforeCoreMutation() |
| AddJarCapacityRejectionRollsBackPreRegisteredIdentity | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:230 | 1 | 1 | public void AddJarCapacityRejectionRollsBackPreRegisteredIdentity() |
| AddJarDuplicateActiveIdentityKeepsCoreRejectionContract | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:272 | 1 | 1 | public void AddJarDuplicateActiveIdentityKeepsCoreRejectionContract() |
| HostCanAddAndTransferJarByStableIds | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:302 | 1 | 1 | public void HostCanAddAndTransferJarByStableIds() |
| DetachedWorkbenchKeepsIdentityAndCanBeReattached | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:327 | 1 | 1 | public void DetachedWorkbenchKeepsIdentityAndCanBeReattached() |
| StateChangedObserverCannotReenterAndCannotBreakCommittedCommand | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:345 | 1 | 1 | public void StateChangedObserverCannotReenterAndCannotBreakCommittedCommand() |
| PreviewOrderIsReadOnlyAndMatchesTheSubsequentStart | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:370 | 1 | 1 | public void PreviewOrderIsReadOnlyAndMatchesTheSubsequentStart() |
| InfeasiblePreviewDoesNotMutateWorldAndMatchesStartRejection | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:410 | 1 | 1 | public void InfeasiblePreviewDoesNotMutateWorldAndMatchesStartRejection() |
| PreviewRejectsInsufficientLiquidWithoutReservingAnything | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:439 | 1 | 1 | public void PreviewRejectsInsufficientLiquidWithoutReservingAnything() |
| SessionCanStartAndAdvanceAnOrderWithoutExposingCoreObjects | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:470 | 1 | 1 | public void SessionCanStartAndAdvanceAnOrderWithoutExposingCoreObjects() |
| ExecutionEventProjectionPreservesActualNonZeroLiquidGateTransfer | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:492 | 1 | 1 | public void ExecutionEventProjectionPreservesActualNonZeroLiquidGateTransfer() |
| AbortedExecutionRecordsReleaseOfUnusedLiquidReservation | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:614 | 1 | 1 | public void AbortedExecutionRecordsReleaseOfUnusedLiquidReservation() |
| SessionRejectsCallsFromNonOwnerThread | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:657 | 1 | 1 | public void SessionRejectsCallsFromNonOwnerThread() |
| ExistingWorkbenchOwnershipConflictMapsToRuleRejected | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:674 | 1 | 1 | public void ExistingWorkbenchOwnershipConflictMapsToRuleRejected() |
| UnknownWorkbenchHandleMapsToNotFound | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:692 | 1 | 1 | public void UnknownWorkbenchHandleMapsToNotFound() |
| HostCanAbortExecutionAndReleaseWorkbenchForDetach | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:703 | 1 | 1 | public void HostCanAbortExecutionAndReleaseWorkbenchForDetach() |
| AbortRejectsUnknownAndTerminalExecutionHandles | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:725 | 1 | 1 | public void AbortRejectsUnknownAndTerminalExecutionHandles() |
| StartOrderCommitFaultIsNotMisreportedAsInfeasible | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:754 | 1 | 1 | public void StartOrderCommitFaultIsNotMisreportedAsInfeasible() |
| CommitFaultedSessionCanBeDisposedWithoutCompensatingTheFaultedWorld | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:794 | 1 | 1 | public void CommitFaultedSessionCanBeDisposedWithoutCompensatingTheFaultedWorld() |
| QueueResultConsumeCommitFaultMarksWaitingExecutionFaulted | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:823 | 1 | 1 | public void QueueResultConsumeCommitFaultMarksWaitingExecutionFaulted() |
| AbortCommitFaultIsReportedAsWorldFaultedInsteadOfSuccess | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:864 | 1 | 1 | public void AbortCommitFaultIsReportedAsWorldFaultedInsteadOfSuccess() |
| AbortRejectsBlankReason | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:912 | 1 | 1 | public void AbortRejectsBlankReason() |
| RuntimeOnlyWorkbenchCreationAdvancesSessionRevisionWithoutWorldCommit | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:922 | 1 | 1 | public void RuntimeOnlyWorkbenchCreationAdvancesSessionRevisionWithoutWorldCommit() |
| StateChangedCarriesMonotonicSessionRevision | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:937 | 1 | 1 | public void StateChangedCarriesMonotonicSessionRevision() |
| StateChangedCoversSuccessfulHostMutationsAndSkipsRejectedCommands | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:958 | 1 | 1 | public void StateChangedCoversSuccessfulHostMutationsAndSkipsRejectedCommands() |
| RemovingJarInvalidatesItsSessionHandle | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:1042 | 1 | 1 | public void RemovingJarInvalidatesItsSessionHandle() |
| ReadingExecutionHistoryDoesNotReRegisterRemovedJarIdentity | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:1077 | 1 | 1 | public void ReadingExecutionHistoryDoesNotReRegisterRemovedJarIdentity() |
| InvalidLiquidEnumIsRejectedAsInvalidArgumentByAddAndTransfer | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:1125 | 1 | 1 | public void InvalidLiquidEnumIsRejectedAsInvalidArgumentByAddAndTransfer() |
| DisposedSessionRejectsFurtherCommands | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:1150 | 1 | 1 | public void DisposedSessionRejectsFurtherCommands() |
| DeliveryRemovesJarFromActiveIdentityIndexesButKeepsHistoryProjection | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:1165 | 1 | 1 | public void DeliveryRemovesJarFromActiveIdentityIndexesButKeepsHistoryProjection() |
| ExecutionEventProjectionPreservesJarIdentityAcrossLockMoveAndDelivery | test | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:1226 | 1 | 1 | public void ExecutionEventProjectionPreservesJarIdentityAcrossLockMoveAndDelivery() |
| Validate | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:20 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:23 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| FaultedWorldOptions | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:30 | 2 | 1 | private static V3WorldOptions FaultedWorldOptions() => new( |
| HostSnapshotExposesFixedTopologyAndWorkbenchIdentitySeparately | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:42 | 1 | 1 | public void HostSnapshotExposesFixedTopologyAndWorkbenchIdentitySeparately() |
| ConcurrentHttpStyleCallsAreSerializedOnTheSessionOwnerThread | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:55 | 1 | 1 | public async Task ConcurrentHttpStyleCallsAreSerializedOnTheSessionOwnerThread() |
| DispatcherDisposeFromOwnerThreadFailsFastInsteadOfDeadlocking | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:66 | 1 | 1 | public void DispatcherDisposeFromOwnerThreadFailsFastInsteadOfDeadlocking() |
| ConcurrentInvokeAndDisposeNeverRaceQueueCompletion | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:76 | 1 | 1 | public async Task ConcurrentInvokeAndDisposeNeverRaceQueueCompletion() |
| ExecutionObservationCapturesWorldAndEventsInsideOneOwnerThreadCall | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:117 | 1 | 1 | public void ExecutionObservationCapturesWorldAndEventsInsideOneOwnerThreadCall() |
| FailedWorldRecreationKeepsThePublishedSessionAndSupplyPair | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:154 | 1 | 1 | public void FailedWorldRecreationKeepsThePublishedSessionAndSupplyPair() |
| FailedWorldRecreationAfterPartialBootstrapKeepsPublishedSessionAndSupplyPair | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:171 | 1 | 1 | public void FailedWorldRecreationAfterPartialBootstrapKeepsPublishedSessionAndSupplyPair() |
| V3JarType | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:182 | 88 | 15 | new V3InitialJar(V3Zone.Resource, new V3JarType("圆", V3Liquid.Empty)), |
| V3JarType | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:183 | 88 | 15 | new V3InitialJar(V3Zone.Resource, new V3JarType("未注册形状", V3Liquid.Empty)), |
| RecreateWorldDuringStateChangedIsRejectedBeforePublishingReplacement | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:202 | 1 | 1 | public void RecreateWorldDuringStateChangedIsRejectedBeforePublishingReplacement() |
| RecreateWorldReplacesFaultedSessionAndDisposesItWithoutCompensation | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:231 | 1 | 1 | public void RecreateWorldReplacesFaultedSessionAndDisposesItWithoutCompensation() |
| ResourceMutationUsesRuntimeAndProducesCommitObservation | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:283 | 1 | 1 | public void ResourceMutationUsesRuntimeAndProducesCommitObservation() |
| OrderPreviewIsReadOnlyAndCarriesWorldAndSessionVersions | test | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:308 | 1 | 1 | public void OrderPreviewIsReadOnlyAndCarriesWorldAndSessionVersions() |
| UninstalledWorkbenchRemainsQueryable | test | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:10 | 1 | 1 | public void UninstalledWorkbenchRemainsQueryable() |
| TryGetWorkbenchZoneReflectsPlacement | test | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:26 | 1 | 1 | public void TryGetWorkbenchZoneReflectsPlacement() |
| EmptySlotHasNoWorkbenchIdentity | test | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:40 | 1 | 1 | public void EmptySlotHasNoWorkbenchIdentity() |
| DuplicateIdentityIsRejectedWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:51 | 1 | 1 | public void DuplicateIdentityIsRejectedWithoutSideEffects() |
| WorkbenchCannotBeInstalledTwice | test | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:70 | 1 | 1 | public void WorkbenchCannotBeInstalledTwice() |
| KnownWorkbenchesAreReadOnly | test | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:85 | 1 | 1 | public void KnownWorkbenchesAreReadOnly() |
| InstalledWorkbenchesTrackAttachAndDetach | test | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:100 | 1 | 1 | public void InstalledWorkbenchesTrackAttachAndDetach() |
| QueriesDistinguishMissingFromUninstalled | test | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:118 | 1 | 1 | public void QueriesDistinguishMissingFromUninstalled() |
| ZoneToWorkbenchIdentityIsConsistent | test | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:130 | 1 | 1 | public void ZoneToWorkbenchIdentityIsConsistent() |
| DetachedWorkbenchKeepsIdentityAfterReattach | test | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:144 | 1 | 1 | public void DetachedWorkbenchKeepsIdentityAfterReattach() |
| SealedWorld | test | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:161 | 32 | 3 | private static World SealedWorld(Workbench? main = null, Workbench? secondary = null) |
| WorkbenchWithIdentity | test | v3/tests/JarSystem.V3.Tests/WorkbenchAddressingTests.cs:169 | 3 | 1 | private static Workbench WorkbenchWithIdentity(WorkbenchId identity) => |
| SealedWorld | test | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:9 | 32 | 3 | private static (World World, Workbench Main, Workbench Secondary) SealedWorld() |
| DifferentInstancesHaveDifferentIdentities | test | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:19 | 1 | 1 | public void DifferentInstancesHaveDifferentIdentities() |
| SameInstanceKeepsIdentityAcrossDetachAndReattach | test | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:28 | 1 | 1 | public void SameInstanceKeepsIdentityAcrossDetachAndReattach() |
| DetachedInstanceRetainsIdentity | test | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:43 | 1 | 1 | public void DetachedInstanceRetainsIdentity() |
| EmptySlotHasNoIdentity | test | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:56 | 1 | 1 | public void EmptySlotHasNoIdentity() |
| TwoSlotsHoldDifferentIdentities | test | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:66 | 1 | 1 | public void TwoSlotsHoldDifferentIdentities() |
| OrdinaryZonesAreNotWorkbenchSlots | test | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:76 | 1 | 1 | public void OrdinaryZonesAreNotWorkbenchSlots() |
| AttachFactCarriesAttachedWorkbenchIdentity | test | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:88 | 1 | 1 | public void AttachFactCarriesAttachedWorkbenchIdentity() |
| DetachFactCarriesDetachedWorkbenchIdentity | test | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:103 | 1 | 1 | public void DetachFactCarriesDetachedWorkbenchIdentity() |
| IdentityDoesNotChangeWithSlotGeneration | test | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:116 | 1 | 1 | public void IdentityDoesNotChangeWithSlotGeneration() |
| RejectedAttachDoesNotChangeIdentityOrSlot | test | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:132 | 1 | 1 | public void RejectedAttachDoesNotChangeIdentityOrSlot() |
| CallerProvidedIdentityIsPreserved | test | v3/tests/JarSystem.V3.Tests/WorkbenchIdentityTests.cs:147 | 1 | 1 | public void CallerProvidedIdentityIsPreserved() |
| FillMainEmptyJarConsumesStoredLiquid | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:9 | 1 | 1 | public void FillMainEmptyJarConsumesStoredLiquid() |
| FillRejectsExtraShape | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:22 | 1 | 1 | public void FillRejectsExtraShape() |
| FillRejectsEmptyStore | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:33 | 1 | 1 | public void FillRejectsEmptyStore() |
| DrainAnySameLiquidFullJar | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:43 | 1 | 1 | public void DrainAnySameLiquidFullJar() |
| DrainRejectsForeignLiquid | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:56 | 1 | 1 | public void DrainRejectsForeignLiquid() |
| ReshapeMainEmptyToExtraCostsStoredLiquid | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:67 | 1 | 1 | public void ReshapeMainEmptyToExtraCostsStoredLiquid() |
| ReshapeMainFullToOtherMainCostsOwnLiquid | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:81 | 1 | 1 | public void ReshapeMainFullToOtherMainCostsOwnLiquid() |
| ReshapeNonMainEmptyToMainCostsStoredLiquid | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:95 | 1 | 1 | public void ReshapeNonMainEmptyToMainCostsStoredLiquid() |
| ReshapeNonMainFullToMainCostsOwnLiquid | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:109 | 1 | 1 | public void ReshapeNonMainFullToMainCostsOwnLiquid() |
| ReshapeRejectsForeignLiquidFullJar | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:123 | 1 | 1 | public void ReshapeRejectsForeignLiquidFullJar() |
| ReshapeRejectsTargetNotAllowed | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:135 | 1 | 1 | public void ReshapeRejectsTargetNotAllowed() |
| OpsDoNotReorderJars | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:147 | 1 | 1 | public void OpsDoNotReorderJars() |
| WorkbenchAllowsSequentialOpsBecauseOneOpIsExecutionRule | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:163 | 1 | 1 | public void WorkbenchAllowsSequentialOpsBecauseOneOpIsExecutionRule() |
| EnabledOpsOrderIsDeterministic | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:177 | 1 | 1 | public void EnabledOpsOrderIsDeterministic() |
| TryAddLiquidKeepsDeclaredTypeWhenEmpty | test | v3/tests/JarSystem.V3.Tests/WorkbenchOperationTests.cs:194 | 1 | 1 | public void TryAddLiquidKeepsDeclaredTypeWhenEmpty() |
| TwoExecutionsExecuteInEnqueueOrder | test | v3/tests/JarSystem.V3.Tests/WorkbenchQueueTests.cs:11 | 1 | 1 | public void TwoExecutionsExecuteInEnqueueOrder() |
| CancelExecutionCompactsQueue | test | v3/tests/JarSystem.V3.Tests/WorkbenchQueueTests.cs:47 | 1 | 1 | public void CancelExecutionCompactsQueue() |
| FailedHeadReportsAndStaysUntilCanceled | test | v3/tests/JarSystem.V3.Tests/WorkbenchQueueTests.cs:81 | 1 | 1 | public void FailedHeadReportsAndStaysUntilCanceled() |
| WorldQueueConsumesOnlyTheExecutingOwnersReservationAtomically | test | v3/tests/JarSystem.V3.Tests/WorkbenchQueueTests.cs:108 | 1 | 1 | public void WorldQueueConsumesOnlyTheExecutingOwnersReservationAtomically() |
| WorldQueueCanConsumeAvailableLiquidWithoutTouchingForeignReservation | test | v3/tests/JarSystem.V3.Tests/WorkbenchQueueTests.cs:131 | 1 | 1 | public void WorldQueueCanConsumeAvailableLiquidWithoutTouchingForeignReservation() |
| WorldQueueCannotConsumeAnotherExecutionsReservation | test | v3/tests/JarSystem.V3.Tests/WorkbenchQueueTests.cs:152 | 1 | 1 | public void WorldQueueCannotConsumeAnotherExecutionsReservation() |
| ExecutionAbortCancelsItsQueuedEntries | test | v3/tests/JarSystem.V3.Tests/WorkbenchQueueTests.cs:174 | 1 | 1 | public void ExecutionAbortCancelsItsQueuedEntries() |
| TakingResultRemovesCachedResult | test | v3/tests/JarSystem.V3.Tests/WorkbenchQueueTests.cs:204 | 1 | 1 | public void TakingResultRemovesCachedResult() |
| CancelingExecutionDropsEntriesAndCachedResults | test | v3/tests/JarSystem.V3.Tests/WorkbenchQueueTests.cs:223 | 1 | 1 | public void CancelingExecutionDropsEntriesAndCachedResults() |
| CreateWorld | test | v3/tests/JarSystem.V3.Tests/WorkbenchReservationAtomicityTests.cs:9 | 87 | 8 | private static (World World, Jar First, Jar Second) CreateWorld(int storedLiquid) |
| QueueConsumesEachExecutionsOwnReservationWithTotalInOneTransition | test | v3/tests/JarSystem.V3.Tests/WorkbenchReservationAtomicityTests.cs:28 | 1 | 1 | public void QueueConsumesEachExecutionsOwnReservationWithTotalInOneTransition() |
| QueueCannotConsumeAnotherExecutionsReservedLiquidAndRejectionHasNoSideEffects | test | v3/tests/JarSystem.V3.Tests/WorkbenchReservationAtomicityTests.cs:63 | 1 | 1 | public void QueueCannotConsumeAnotherExecutionsReservedLiquidAndRejectionHasNoSideEffects() |
| WorkbenchCommandsAddAndRemoveJar | test | v3/tests/JarSystem.V3.Tests/WorkbenchResourceTests.cs:11 | 1 | 1 | public void WorkbenchCommandsAddAndRemoveJar() |
| WorkbenchCommandsRejectUninstalledIdentity | test | v3/tests/JarSystem.V3.Tests/WorkbenchResourceTests.cs:25 | 1 | 1 | public void WorkbenchCommandsRejectUninstalledIdentity() |
| JarTransferUsesZoneAndWorkbenchAsAddresses | test | v3/tests/JarSystem.V3.Tests/WorkbenchResourceTests.cs:42 | 1 | 1 | public void JarTransferUsesZoneAndWorkbenchAsAddresses() |
| CrossZoneJarTransferCreatesOneWorldCommit | test | v3/tests/JarSystem.V3.Tests/WorkbenchResourceTests.cs:66 | 1 | 1 | public void CrossZoneJarTransferCreatesOneWorldCommit() |
| LiquidTransferUsesZoneAndWorkbenchAsAddresses | test | v3/tests/JarSystem.V3.Tests/WorkbenchResourceTests.cs:87 | 1 | 1 | public void LiquidTransferUsesZoneAndWorkbenchAsAddresses() |
| CrossZoneLiquidTransferCreatesOneWorldCommit | test | v3/tests/JarSystem.V3.Tests/WorkbenchResourceTests.cs:104 | 1 | 1 | public void CrossZoneLiquidTransferCreatesOneWorldCommit() |
| JarTransfersBetweenWorkbenches | test | v3/tests/JarSystem.V3.Tests/WorkbenchResourceTests.cs:124 | 1 | 1 | public void JarTransfersBetweenWorkbenches() |
| ReservedLiquidLivesOnWorkbenchAndBlocksDetach | test | v3/tests/JarSystem.V3.Tests/WorkbenchResourceTests.cs:143 | 1 | 1 | public void ReservedLiquidLivesOnWorkbenchAndBlocksDetach() |
| ReservationsAreIsolatedPerWorkbench | test | v3/tests/JarSystem.V3.Tests/WorkbenchResourceTests.cs:165 | 1 | 1 | public void ReservationsAreIsolatedPerWorkbench() |
| AttachedWorkbenchParticipatesInScheduling | test | v3/tests/JarSystem.V3.Tests/WorkbenchResourceTests.cs:180 | 1 | 1 | public void AttachedWorkbenchParticipatesInScheduling() |
| Sealed | test | v3/tests/JarSystem.V3.Tests/WorkbenchResourceTests.cs:194 | 5 | 1 | private static World Sealed(Workbench? main = null) |
| ModelBoundariesCarryInstalledWorkbenchIdentity | test | v3/tests/JarSystem.V3.Tests/WorkbenchRouteIdentityTests.cs:14 | 1 | 1 | public void ModelBoundariesCarryInstalledWorkbenchIdentity() |
| EmptySlotContributesNoWorkbenchIdentity | test | v3/tests/JarSystem.V3.Tests/WorkbenchRouteIdentityTests.cs:31 | 1 | 1 | public void EmptySlotContributesNoWorkbenchIdentity() |
| MonitorReadoutCarriesRouteWorkbenchIdentity | test | v3/tests/JarSystem.V3.Tests/WorkbenchRouteIdentityTests.cs:45 | 1 | 1 | public void MonitorReadoutCarriesRouteWorkbenchIdentity() |
| Demand | test | v3/tests/JarSystem.V3.Tests/WorkbenchRouteIdentityTests.cs:59 | 141 | 16 | private static OrderDemand Demand( |
| EmptySlot | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:9 | 13 | 1 | private static Zone EmptySlot() => |
| AttachToEmptySlotBindsWorkbenchAndWiresChanged | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:13 | 1 | 1 | public void AttachToEmptySlotBindsWorkbenchAndWiresChanged() |
| AttachToOccupiedSlotIsRejectedWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:32 | 2 | 2 | public void AttachToOccupiedSlotIsRejectedWithoutSideEffects() |
| AttachWorkbenchOwnedByAnotherZoneIsRejected | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:50 | 1 | 1 | public void AttachWorkbenchOwnedByAnotherZoneIsRejected() |
| AttachWorkbenchWithQueuedOperationIsRejected | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:67 | 1 | 1 | public void AttachWorkbenchWithQueuedOperationIsRejected() |
| AttachWorkbenchWithPendingResultIsRejected | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:85 | 1 | 1 | public void AttachWorkbenchWithPendingResultIsRejected() |
| DetachEmptySlotIsRejected | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:104 | 2 | 2 | public void DetachEmptySlotIsRejected() |
| DetachIdleSlotPreservesInstanceResources | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:117 | 1 | 1 | public void DetachIdleSlotPreservesInstanceResources() |
| DetachWithLockedJarIsRejectedWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:141 | 2 | 2 | public void DetachWithLockedJarIsRejectedWithoutSideEffects() |
| DetachWithReservationIsRejectedWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:160 | 1 | 1 | public void DetachWithReservationIsRejectedWithoutSideEffects() |
| DetachWithQueuedOperationIsRejected | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:177 | 1 | 1 | public void DetachWithQueuedOperationIsRejected() |
| ReattachSameInstanceRestoresResources | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:195 | 1 | 1 | public void ReattachSameInstanceRestoresResources() |
| ConstructorAttachIsRecordedAsOccupied | test | v3/tests/JarSystem.V3.Tests/WorkbenchSlotTests.cs:215 | 1 | 1 | public void ConstructorAttachIsRecordedAsOccupied() |
| CreateWorld | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:12 | 87 | 8 | private static World CreateWorld() => new(TestData.MainWorkbench(), TestData.Secondary()); |
| params | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:14 | 16 | 16 | private static OrderDemand Demand(OrderType type, params (string Shape, LiquidMark Liquid, int Count)[] items) |
| SealRejectsBootstrapButKeepsRuntimeCommandsAvailable | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:26 | 1 | 1 | public void SealRejectsBootstrapButKeepsRuntimeCommandsAvailable() |
| SealedWorldStillSatisfiesInvariants | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:44 | 1 | 1 | public void SealedWorldStillSatisfiesInvariants() |
| SealRejectsWorldWithAnExecutionLock | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:54 | 1 | 1 | public void SealRejectsWorldWithAnExecutionLock() |
| SealRejectsWorldWithAnOrphanLiquidReservation | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:69 | 1 | 1 | public void SealRejectsWorldWithAnOrphanLiquidReservation() |
| RejectedLockDoesNotAdvanceExecutionId | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:83 | 1 | 1 | public void RejectedLockDoesNotAdvanceExecutionId() |
| PeekDoesNotAdvanceExecutionId | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:100 | 1 | 1 | public void PeekDoesNotAdvanceExecutionId() |
| FailedTransitionDoesNotCommitPeekedExecutionId | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:109 | 1 | 1 | public void FailedTransitionDoesNotCommitPeekedExecutionId() |
| SuccessfulTransitionCommitsAssignedExecutionId | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:129 | 1 | 1 | public void SuccessfulTransitionCommitsAssignedExecutionId() |
| LockPublishesOneChangeForTheResourceZone | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:144 | 1 | 1 | public void LockPublishesOneChangeForTheResourceZone() |
| GatePublishesOneChangeForTheResourceZone | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:157 | 1 | 1 | public void GatePublishesOneChangeForTheResourceZone() |
| ObserverCannotReenterWorldCommandAndOuterCommitCompletes | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:173 | 1 | 1 | public void ObserverCannotReenterWorldCommandAndOuterCommitCompletes() |
| ObserverCannotReenterExecutionStep | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:191 | 1 | 1 | public void ObserverCannotReenterExecutionStep() |
| ExecutionCountersTrackLocalWorkOnly | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:226 | 1 | 1 | public void ExecutionCountersTrackLocalWorkOnly() |
| CommittedTransitionScopeRejectsFurtherChanges | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:240 | 1 | 1 | public void CommittedTransitionScopeRejectsFurtherChanges() |
| RejectedTransitionWithRegisteredChangeFaultsWorld | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:256 | 1 | 1 | public void RejectedTransitionWithRegisteredChangeFaultsWorld() |
| TransitionBodyMutationExceptionConsumesCandidateCommitId | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:280 | 1 | 1 | public void TransitionBodyMutationExceptionConsumesCandidateCommitId() |
| SealRejectsUnconsumedQueueResultEvenWhenQueueIsEmpty | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:299 | 1 | 1 | public void SealRejectsUnconsumedQueueResultEvenWhenQueueIsEmpty() |
| WorkbenchOperationPublishesOneChangeForTheWorkbenchZone | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:324 | 1 | 1 | public void WorkbenchOperationPublishesOneChangeForTheWorkbenchZone() |
| ObserverCannotReenterExecutionApply | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:349 | 1 | 1 | public void ObserverCannotReenterExecutionApply() |
| ObserverCannotReenterExecutionRunQueuePump | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:389 | 1 | 1 | public void ObserverCannotReenterExecutionRunQueuePump() |
| CoreStateWriteSurfacesRemainInternal | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:436 | 1 | 1 | public void CoreStateWriteSurfacesRemainInternal() |
| RemovedWriteSurfacesStayRemoved | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:482 | 1 | 1 | public void RemovedWriteSurfacesStayRemoved() |
| OnCommitted | test | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:495 | 13 | 7 | public void OnCommitted(CommitInfo info, WorldResourceSnapshot? snapshot) => action(info, snapshot); |
| OnCommitted | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:31 | 13 | 7 | public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) |
| OnCommitted | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:46 | 13 | 7 | public void OnCommitted(CommitInfo commit, WorldResourceSnapshot? snapshot) => Calls++; |
| CreateWorld | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:49 | 87 | 8 | private static World CreateWorld() => new(TestData.MainWorkbench(), TestData.Secondary()); |
| AddToResource | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:51 | 10 | 1 | private static WorldCommandResult AddToResource(World world, Jar jar) => |
| ObserverSeesCommittedVersionAndChangedZonesAfterPublish | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:59 | 1 | 1 | public void ObserverSeesCommittedVersionAndChangedZonesAfterPublish() |
| SnapshotAndChangedZoneCarryWorkbenchIdentityAndGeneration | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:81 | 1 | 1 | public void SnapshotAndChangedZoneCarryWorkbenchIdentityAndGeneration() |
| DetachedZoneObservationReportsEmptySlotWhileFactRetainsDetachedIdentity | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:104 | 1 | 1 | public void DetachedZoneObservationReportsEmptySlotWhileFactRetainsDetachedIdentity() |
| RejectedTransitionDoesNotNotifyObservers | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:126 | 1 | 1 | public void RejectedTransitionDoesNotNotifyObservers() |
| ObserverExceptionIsIsolatedAndLaterObserversStillRun | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:141 | 1 | 1 | public void ObserverExceptionIsIsolatedAndLaterObserversStillRun() |
| ObserverWhoseWantsSnapshotThrowsIsSkippedAndRecorded | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:158 | 1 | 1 | public void ObserverWhoseWantsSnapshotThrowsIsSkippedAndRecorded() |
| ObserverCannotReenterWorldOrMutateSnapshot | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:171 | 1 | 1 | public void ObserverCannotReenterWorldOrMutateSnapshot() |
| ObserverCannotUseInternalVersionOrExecutionIdMutators | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:209 | 1 | 1 | public void ObserverCannotUseInternalVersionOrExecutionIdMutators() |
| ObserverCanOptOutOfSnapshot | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:241 | 1 | 1 | public void ObserverCanOptOutOfSnapshot() |
| ObserverRegisteredDuringNotificationStartsNextCommit | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:254 | 1 | 1 | public void ObserverRegisteredDuringNotificationStartsNextCommit() |
| UnregisterStopsNotifications | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:271 | 1 | 1 | public void UnregisterStopsNotifications() |
| SnapshotIncludesWorkbenchQueueAndReservationLedger | test | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:284 | 1 | 1 | public void SnapshotIncludesWorkbenchQueueAndReservationLedger() |
| PublicObserverReceivesOneImmutablePostCommitSnapshotPerSuccessfulCommit | test | v3/tests/JarSystem.V3.Tests/WorldCommitStreamTests.cs:9 | 1 | 1 | public void PublicObserverReceivesOneImmutablePostCommitSnapshotPerSuccessfulCommit() |
| ResourceCommandsAndTransfersArePublishedAsOrderedWorldCommits | test | v3/tests/JarSystem.V3.Tests/WorldCommitStreamTests.cs:31 | 1 | 1 | public void ResourceCommandsAndTransfersArePublishedAsOrderedWorldCommits() |
| PublicObserverCannotWriteWorldAndDisposalStopsFutureNotifications | test | v3/tests/JarSystem.V3.Tests/WorldCommitStreamTests.cs:58 | 1 | 1 | public void PublicObserverCannotWriteWorldAndDisposalStopsFutureNotifications() |
| ValidWorldHasNoProblems | test | v3/tests/JarSystem.V3.Tests/WorldInvariantTests.cs:10 | 1 | 1 | public void ValidWorldHasNoProblems() |
| ActiveExecutionReservationsAreRecognizedAndTerminalReservationsAreRejected | test | v3/tests/JarSystem.V3.Tests/WorldInvariantTests.cs:22 | 1 | 1 | public void ActiveExecutionReservationsAreRecognizedAndTerminalReservationsAreRejected() |
| QueueEntriesMustReferenceAnActiveExecutionAndItsLockedJar | test | v3/tests/JarSystem.V3.Tests/WorldInvariantTests.cs:56 | 1 | 1 | public void QueueEntriesMustReferenceAnActiveExecutionAndItsLockedJar() |
| DetectsCachedQueueResultForTerminalExecution | test | v3/tests/JarSystem.V3.Tests/WorldInvariantTests.cs:93 | 1 | 1 | public void DetectsCachedQueueResultForTerminalExecution() |
| DetectsJarInTwoZones | test | v3/tests/JarSystem.V3.Tests/WorldInvariantTests.cs:119 | 1 | 1 | public void DetectsJarInTwoZones() |
| Demand | test | v3/tests/JarSystem.V3.Tests/WorldMonitorTests.cs:13 | 141 | 16 | private static OrderDemand Demand( |
| UserExample | test | v3/tests/JarSystem.V3.Tests/WorldMonitorTests.cs:26 | 12 | 2 | private static (World World, OrderDemand Order, Jar Produced) UserExample() |
| TryRun | test | v3/tests/JarSystem.V3.Tests/WorldMonitorTests.cs:39 | 6 | 1 | private static bool TryRun( |
| UnderlyingMonitorIsNotExposedByWorldMonitor | test | v3/tests/JarSystem.V3.Tests/WorldMonitorTests.cs:75 | 1 | 1 | public void UnderlyingMonitorIsNotExposedByWorldMonitor() |
| FeasibleOrderStartsAndDelivers | test | v3/tests/JarSystem.V3.Tests/WorldMonitorTests.cs:83 | 1 | 1 | public void FeasibleOrderStartsAndDelivers() |
| InfeasibleOrderCannotStart | test | v3/tests/JarSystem.V3.Tests/WorldMonitorTests.cs:100 | 1 | 1 | public void InfeasibleOrderCannotStart() |
| PlayerMustTickBeforeSelecting | test | v3/tests/JarSystem.V3.Tests/WorldMonitorTests.cs:113 | 1 | 1 | public void PlayerMustTickBeforeSelecting() |
| TickIsExplicitAndReadOnly | test | v3/tests/JarSystem.V3.Tests/WorldMonitorTests.cs:124 | 1 | 1 | public void TickIsExplicitAndReadOnly() |
| StartRemovesFeasibleAndUpdatesReadout | test | v3/tests/JarSystem.V3.Tests/WorldMonitorTests.cs:140 | 1 | 1 | public void StartRemovesFeasibleAndUpdatesReadout() |
| CreateWorld | test | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:13 | 87 | 8 | private static World CreateWorld(int mainJarCapacity = 2) => |
| RejectedTransitionThatAlreadyChangedStateFaultsWorld | test | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:26 | 1 | 1 | public void RejectedTransitionThatAlreadyChangedStateFaultsWorld() |
| WorldRejectsJarWhenTargetCapacityIsFull | test | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:51 | 1 | 1 | public void WorldRejectsJarWhenTargetCapacityIsFull() |
| WorldRejectsSameJarInAnotherZone | test | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:60 | 1 | 1 | public void WorldRejectsSameJarInAnotherZone() |
| WorldRejectsJarAlreadyOwnedByExecution | test | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:72 | 1 | 1 | public void WorldRejectsJarAlreadyOwnedByExecution() |
| WorldRejectsRemovingExecutionOwnedJarWithoutThrowing | test | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:83 | 1 | 1 | public void WorldRejectsRemovingExecutionOwnedJarWithoutThrowing() |
| WorldRejectsForeignZone | test | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:95 | 1 | 1 | public void WorldRejectsForeignZone() |
| WorldEnforcesLiquidAcceptanceAndCapacity | test | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:105 | 1 | 1 | public void WorldEnforcesLiquidAcceptanceAndCapacity() |
| WorldCannotRemoveReservedLiquid | test | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:116 | 1 | 1 | public void WorldCannotRemoveReservedLiquid() |
| PublicCollectionViewsCannotMutateWorldBackingCollections | test | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:128 | 1 | 1 | public void PublicCollectionViewsCannotMutateWorldBackingCollections() |
| ModelAndMonitorSnapshotsCannotBeMutatedThroughCollectionCasts | test | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:165 | 1 | 1 | public void ModelAndMonitorSnapshotsCannotBeMutatedThroughCollectionCasts() |
| DirectMutationMethodsAreNotPublicApi | test | v3/tests/JarSystem.V3.Tests/WorldMutationBoundaryTests.cs:235 | 1 | 1 | public void DirectMutationMethodsAreNotPublicApi() |
| Validate | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:16 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:19 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| Validate | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:31 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:34 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| Validate | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:46 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:49 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| Demand | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:56 | 141 | 16 | private static OrderDemand Demand( |
| TwoWaysWorld | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:69 | 11 | 2 | private static World TwoWaysWorld() |
| LongDemand | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:76 | 12 | 2 | private static OrderDemand LongDemand() => |
| CircleDemand | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:79 | 3 | 1 | private static OrderDemand CircleDemand() => |
| StartBoth | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:87 | 4 | 1 | private static (World World, WorldScheduler Scheduler, Execution Long, Execution Circle) StartBoth() |
| WaitingExecutionBecomesFaultedWhenWorldWasFaultedByAnotherCommit | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:104 | 1 | 1 | public void WaitingExecutionBecomesFaultedWhenWorldWasFaultedByAnotherCommit() |
| QueueResultConsumeCommitFaultMarksExecutionFaultedAndPreservesFaultedWorldEvidence | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:142 | 1 | 1 | public void QueueResultConsumeCommitFaultMarksExecutionFaultedAndPreservesFaultedWorldEvidence() |
| AbortCommitFaultRetainsAppliedCleanupButMarksExecutionFaulted | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:196 | 1 | 1 | public void AbortCommitFaultRetainsAppliedCleanupButMarksExecutionFaulted() |
| TwoOrdersShareMainWorkbenchWithoutBlocking | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:241 | 1 | 1 | public void TwoOrdersShareMainWorkbenchWithoutBlocking() |
| InterleavedExecutionsKeepSameZoneLiquidReservationsIsolated | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:257 | 1 | 1 | public void InterleavedExecutionsKeepSameZoneLiquidReservationsIsolated() |
| TwoOrdersDoNotShareReservedStoredLiquid | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:314 | 1 | 1 | public void TwoOrdersDoNotShareReservedStoredLiquid() |
| ReservedLaterGateLiquidCannotBeTakenByAnotherOrder | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:335 | 1 | 1 | public void ReservedLaterGateLiquidCannotBeTakenByAnotherOrder() |
| LaterGateLiquidReservationIsReleasedAfterDelivery | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:353 | 1 | 1 | public void LaterGateLiquidReservationIsReleasedAfterDelivery() |
| FailedExecutionCancelsItsQueuedOperationAndOtherKeepsGoing | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:371 | 1 | 1 | public void FailedExecutionCancelsItsQueuedOperationAndOtherKeepsGoing() |
| SameStartOrderProducesSameTrace | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:398 | 1 | 1 | public void SameStartOrderProducesSameTrace() |
| RunOnce | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:400 | 9 | 2 | static List<(int ExecutionId, ExecutionState Before, ExecutionState After, bool Advanced)> RunOnce() |
| BlockedDetectsWaitingExecutionWhoseQueueEntryWasLost | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:415 | 1 | 1 | public void BlockedDetectsWaitingExecutionWhoseQueueEntryWasLost() |
| TickCountsExecutionsThatEnterWorkbenchWaitThisRound | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:439 | 1 | 1 | public void TickCountsExecutionsThatEnterWorkbenchWaitThisRound() |
| SchedulerStartsTheRulePathSelectedByMonitor | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:456 | 1 | 1 | public void SchedulerStartsTheRulePathSelectedByMonitor() |
| InfeasibleOrderIsNotStarted | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:476 | 1 | 1 | public void InfeasibleOrderIsNotStarted() |
| Validate | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:493 | 28 | 10 | public WorldCommandResult Validate(CommitContext context, IReadOnlyList<ICommitFact> facts) => |
| Apply | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:496 | 26 | 10 | public void Apply(CommitContext context, IReadOnlyList<ICommitFact> facts) |
| WorkbenchOperationFactRecordsActualAppliedIdentityAndTypes | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:523 | 1 | 1 | public void WorkbenchOperationFactRecordsActualAppliedIdentityAndTypes() |
| RejectedWorkbenchOperationDoesNotPublishAppliedFactOrMutateResources | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:545 | 1 | 1 | public void RejectedWorkbenchOperationDoesNotPublishAppliedFactOrMutateResources() |
| ManualWorkbenchApplyCommitFaultRetainsAppliedOperationAndFaultEvidence | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:565 | 1 | 1 | public void ManualWorkbenchApplyCommitFaultRetainsAppliedOperationAndFaultEvidence() |
| QueueExecuteCommitFaultRetainsAppliedOperationAndPendingResult | test | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:597 | 1 | 1 | public void QueueExecuteCommitFaultRetainsAppliedOperationAndPendingResult() |
| CreateWorld | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:10 | 87 | 8 | private static World CreateWorld() => |
| SealedWorld | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:13 | 32 | 3 | private static World SealedWorld() |
| AttachWorkbenchCommitsOnceWithFactAndVersions | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:21 | 1 | 1 | public void AttachWorkbenchCommitsOnceWithFactAndVersions() |
| AttachBeforeSealIsRejectedWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:48 | 1 | 1 | public void AttachBeforeSealIsRejectedWithoutSideEffects() |
| AttachToOccupiedSlotIsRejectedWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:64 | 2 | 2 | public void AttachToOccupiedSlotIsRejectedWithoutSideEffects() |
| AttachToNonSlotZoneIsRejected | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:82 | 1 | 1 | public void AttachToNonSlotZoneIsRejected() |
| DetachIdleSlotCommitsOnceWithFactAndVersions | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:94 | 1 | 1 | public void DetachIdleSlotCommitsOnceWithFactAndVersions() |
| DetachBeforeSealIsRejected | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:119 | 1 | 1 | public void DetachBeforeSealIsRejected() |
| DetachEmptySlotIsRejected | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:131 | 2 | 2 | public void DetachEmptySlotIsRejected() |
| DetachWithActiveExecutionIsRejectedUntilAbort | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:145 | 1 | 1 | public void DetachWithActiveExecutionIsRejectedUntilAbort() |
| DetachWithQueuedOperationIsRejectedByWorldCommandWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:174 | 1 | 1 | public void DetachWithQueuedOperationIsRejectedByWorldCommandWithoutSideEffects() |
| DetachWithPendingQueueResultIsRejectedByWorldCommandWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:198 | 1 | 1 | public void DetachWithPendingQueueResultIsRejectedByWorldCommandWithoutSideEffects() |
| DetachWithLockedJarIsRejectedWithoutSideEffects | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:226 | 2 | 2 | public void DetachWithLockedJarIsRejectedWithoutSideEffects() |
| DetachKeepsInstanceResourcesAndReattachRestoresThem | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:245 | 1 | 1 | public void DetachKeepsInstanceResourcesAndReattachRestoresThem() |
| RejectedOffersProduceNoFact | test | v3/tests/JarSystem.V3.Tests/WorldSlotCommandTests.cs:266 | 1 | 1 | public void RejectedOffersProduceNoFact() |
| RouteAIsResourceMainOrder | test | v3/tests/JarSystem.V3.Tests/WorldTopologyTests.cs:9 | 1 | 1 | public void RouteAIsResourceMainOrder() |
| RouteBIsResourceMainSecondaryOrder | test | v3/tests/JarSystem.V3.Tests/WorldTopologyTests.cs:22 | 1 | 1 | public void RouteBIsResourceMainSecondaryOrder() |
| ZoneCapacitiesAreDeclaredByTheZoneItself | test | v3/tests/JarSystem.V3.Tests/WorldTopologyTests.cs:35 | 1 | 1 | public void ZoneCapacitiesAreDeclaredByTheZoneItself() |
| WorkbenchZonesDelegateJarSlots | test | v3/tests/JarSystem.V3.Tests/WorldTopologyTests.cs:47 | 1 | 1 | public void WorkbenchZonesDelegateJarSlots() |
| BuildWorld | test | v3/tests/JarSystem.V3.Tests/WorldTopologyTests.cs:62 | 5 | 1 | private static World BuildWorld() => |
| ZoneVersionOnlyInvalidatesRoutesThatUseIt | test | v3/tests/JarSystem.V3.Tests/WorldVersionTests.cs:10 | 1 | 1 | public void ZoneVersionOnlyInvalidatesRoutesThatUseIt() |
| LockingAndReleasingJarsTouchesRouteVersion | test | v3/tests/JarSystem.V3.Tests/WorldVersionTests.cs:30 | 1 | 1 | public void LockingAndReleasingJarsTouchesRouteVersion() |
| JarTransferPublishesChangedOnlyAfterBothZonesCommit | test | v3/tests/JarSystem.V3.Tests/ZonePrimitiveTransitionTests.cs:10 | 1 | 1 | public void JarTransferPublishesChangedOnlyAfterBothZonesCommit() |
| LiquidTransferPublishesChangedOnlyAfterBothZonesCommit | test | v3/tests/JarSystem.V3.Tests/ZonePrimitiveTransitionTests.cs:40 | 1 | 1 | public void LiquidTransferPublishesChangedOnlyAfterBothZonesCommit() |
| OrdinaryZoneCanHoldYinAndYangTogetherWithSharedCapacity | test | v3/tests/JarSystem.V3.Tests/ZonePrimitiveTransitionTests.cs:71 | 1 | 1 | public void OrdinaryZoneCanHoldYinAndYangTogetherWithSharedCapacity() |
| LiquidReservationsAreIsolatedByType | test | v3/tests/JarSystem.V3.Tests/ZonePrimitiveTransitionTests.cs:86 | 1 | 1 | public void LiquidReservationsAreIsolatedByType() |
| MultiLiquidZoneRequiresExplicitTypeForRemoval | test | v3/tests/JarSystem.V3.Tests/ZonePrimitiveTransitionTests.cs:103 | 1 | 1 | public void MultiLiquidZoneRequiresExplicitTypeForRemoval() |
| SameZoneLiquidTransferIsRejectedWithoutNotification | test | v3/tests/JarSystem.V3.Tests/ZonePrimitiveTransitionTests.cs:117 | 1 | 1 | public void SameZoneLiquidTransferIsRejectedWithoutNotification() |
| RejectedTransfersDoNotPublishOrChangeEitherZone | test | v3/tests/JarSystem.V3.Tests/ZonePrimitiveTransitionTests.cs:131 | 1 | 1 | public void RejectedTransfersDoNotPublishOrChangeEitherZone() |
| WorldWithMainCapacity | test | v3/tests/JarSystem.V3.Tests/ZoneTransferTests.cs:10 | 2 | 1 | private static World WorldWithMainCapacity(int jarCapacity) => |
| TransfersExactlyOneJarPerCall | test | v3/tests/JarSystem.V3.Tests/ZoneTransferTests.cs:23 | 1 | 1 | public void TransfersExactlyOneJarPerCall() |
| RejectsWhenTargetJarCapacityIsFull | test | v3/tests/JarSystem.V3.Tests/ZoneTransferTests.cs:37 | 1 | 1 | public void RejectsWhenTargetJarCapacityIsFull() |
| TransfersOneLiquidUnitPerCall | test | v3/tests/JarSystem.V3.Tests/ZoneTransferTests.cs:54 | 1 | 1 | public void TransfersOneLiquidUnitPerCall() |
| OrderZoneAcceptsJarsButRejectsLiquid | test | v3/tests/JarSystem.V3.Tests/ZoneTransferTests.cs:70 | 1 | 1 | public void OrderZoneAcceptsJarsButRejectsLiquid() |
| RejectsJarOwnedByAnotherExecution | test | v3/tests/JarSystem.V3.Tests/ZoneTransferTests.cs:82 | 1 | 1 | public void RejectsJarOwnedByAnotherExecution() |
| RejectsLiquidTypeThatTargetDoesNotAccept | test | v3/tests/JarSystem.V3.Tests/ZoneTransferTests.cs:95 | 1 | 1 | public void RejectsLiquidTypeThatTargetDoesNotAccept() |
| PartialReservedLiquidTransferKeepsUnmovedSourceLiquidReserved | test | v3/tests/JarSystem.V3.Tests/ZoneTransferTests.cs:105 | 1 | 1 | public void PartialReservedLiquidTransferKeepsUnmovedSourceLiquidReserved() |
| DeliveryBatchRejectsWithoutRemovingAnyJarWhenOwnershipIsMixed | test | v3/tests/JarSystem.V3.Tests/ZoneTransferTests.cs:135 | 1 | 1 | public void DeliveryBatchRejectsWithoutRemovingAnyJarWhenOwnershipIsMixed() |
| ReservedLiquidCannotBeTransferredByAnotherCaller | test | v3/tests/JarSystem.V3.Tests/ZoneTransferTests.cs:160 | 1 | 1 | public void ReservedLiquidCannotBeTransferredByAnotherCaller() |

## 字段/属性式成员声明候选

| Name | Access | Definition | Lexical occurrences | Files | Declaration excerpt |
|---|---|---|---:|---:|---|
| LiquidSlotPeriodTicks | private | fps-world/GameSession.cs:15 | 4 | 1 | private const int LiquidSlotPeriodTicks = 20; |
| ElementJarPeriodTicks | private | fps-world/GameSession.cs:16 | 4 | 1 | private const int ElementJarPeriodTicks = 20; |
| ResourceTypeStockLimit | private | fps-world/GameSession.cs:17 | 3 | 1 | private const int ResourceTypeStockLimit = 6; |
| _innateElementKind | private | fps-world/GameSession.cs:18 | 11 | 1 | private ElementKind _innateElementKind = ElementKind.Fire; |
| _activeLiquidSlotType | private | fps-world/GameSession.cs:19 | 11 | 1 | private V3Liquid _activeLiquidSlotType = V3Liquid.Yang; |
| _characterId | private | fps-world/GameSession.cs:20 | 6 | 1 | private string _characterId = "ranger-01"; |
| _skillSlotAssignments | private | fps-world/GameSession.cs:21 | 8 | 1 | private IReadOnlyList<string> _skillSlotAssignments = Array.AsReadOnly(new[] { "pulse" }); |
| _loadoutSnapshot | private | fps-world/GameSession.cs:22 | 4 | 1 | private LoadoutSnapshot? _loadoutSnapshot; |
| _launched | private | fps-world/GameSession.cs:23 | 6 | 1 | private bool _launched; |
| _sync | private | fps-world/GameSession.cs:24 | 9 | 1 | private readonly object _sync = new(); |
| _ownerWork | private | fps-world/GameSession.cs:25 | 4 | 1 | private readonly System.Collections.Concurrent.BlockingCollection<Action> _ownerWork = new(); |
| _ownerThread | private | fps-world/GameSession.cs:26 | 13 | 3 | private readonly Thread _ownerThread; |
| _events | private | fps-world/GameSession.cs:29 | 18 | 3 | private readonly List<GameEventDto> _events = new(); |
| _flowFrames | private | fps-world/GameSession.cs:30 | 10 | 1 | private readonly List<FlowFrameDto> _flowFrames = new(); |
| _startingSkillId | private | fps-world/GameSession.cs:31 | 5 | 1 | private string? _startingSkillId; |
| _flowFrameId | private | fps-world/GameSession.cs:32 | 4 | 1 | private long _flowFrameId; |
| _log | private | fps-world/GameSession.cs:33 | 6 | 1 | private readonly List<string> _log = new(); |
| _activeEffects | private | fps-world/GameSession.cs:34 | 8 | 1 | private readonly List<ActiveSkillEffectDto> _activeEffects = new(); |
| _activeEffectId | private | fps-world/GameSession.cs:35 | 3 | 1 | private long _activeEffectId = 0; |
| _session | private | fps-world/GameSession.cs:36 | 39 | 2 | private V3WorldSession _session = null!; |
| _lastCommitId | private | fps-world/GameSession.cs:37 | 4 | 1 | private long _lastCommitId; |
| _tick | private | fps-world/GameSession.cs:38 | 18 | 2 | private int _tick; |
| _eventId | private | fps-world/GameSession.cs:39 | 3 | 1 | private long _eventId; |
| KillsPerWave | private | fps-world/GameSession.cs:40 | 6 | 1 | private const int KillsPerWave = 4; |
| MissionWaveCount | private | fps-world/GameSession.cs:41 | 4 | 1 | private const int MissionWaveCount = 3; |
| MissionKillGoal | private | fps-world/GameSession.cs:42 | 5 | 1 | private const int MissionKillGoal = KillsPerWave * MissionWaveCount; |
| _missionKills | private | fps-world/GameSession.cs:43 | 9 | 1 | private int _missionKills; |
| _pulseDeliveries | private | fps-world/GameSession.cs:44 | 6 | 1 | private int _pulseDeliveries; |
| _missionCompleted | private | fps-world/GameSession.cs:45 | 6 | 1 | private bool _missionCompleted; |
| _unlockedSkillSlots | private | fps-world/GameSession.cs:46 | 6 | 1 | private int _unlockedSkillSlots = 2; |
| _permanentSkillSlots | private | fps-world/GameSession.cs:47 | 6 | 1 | private int _permanentSkillSlots = 2; |
| _ownsBeamSkillStone | private | fps-world/GameSession.cs:48 | 3 | 1 | private bool _ownsBeamSkillStone; |
| _lastScheduler | private | fps-world/GameSession.cs:49 | 4 | 1 | private SchedulerStateDto? _lastScheduler; |
| Definition | public | fps-world/GameSession.cs:1063 | 16 | 1 | public SkillDefinition Definition { get; } = definition; |
| Id | public | fps-world/GameSession.cs:1064 | 380 | 44 | public string Id { get; } = definition.Id; |
| Name | public | fps-world/GameSession.cs:1065 | 196 | 32 | public string Name { get; } = definition.Name; |
| Description | public | fps-world/GameSession.cs:1066 | 29 | 15 | public string Description { get; } = definition.Description; |
| OutputShape | public | fps-world/GameSession.cs:1067 | 4 | 2 | public string OutputShape { get; } = definition.OutputShape; |
| Radius | public | fps-world/GameSession.cs:1068 | 14 | 2 | public int Radius { get; } = definition.Radius; |
| Width | public | fps-world/GameSession.cs:1069 | 14 | 2 | public int Width { get; } = definition.Width; |
| Length | public | fps-world/GameSession.cs:1070 | 96 | 19 | public int Length { get; } = definition.Length; |
| Damage | public | fps-world/GameSession.cs:1071 | 14 | 2 | public int Damage { get; } = definition.Damage; |
| OrderType | public | fps-world/GameSession.cs:1072 | 264 | 42 | public V3OrderType OrderType { get; } = definition.OrderType; |
| Unlocked | public | fps-world/GameSession.cs:1073 | 14 | 2 | public bool Unlocked { get; set; } = definition.InitiallyUnlocked; |
| Handle | public | fps-world/GameSession.cs:1074 | 17 | 7 | public V3ExecutionHandle? Handle { get; set; } |
| ObservedEventCount | public | fps-world/GameSession.cs:1075 | 5 | 1 | public int ObservedEventCount { get; set; } |
| LastFeasible | public | fps-world/GameSession.cs:1076 | 5 | 1 | public bool LastFeasible { get; set; } |
| TargetX | public | fps-world/GameSession.cs:1077 | 4 | 1 | public double TargetX { get; set; } |
| TargetY | public | fps-world/GameSession.cs:1078 | 4 | 1 | public double TargetY { get; set; } |
| OriginX | public | fps-world/GameSession.cs:1079 | 9 | 3 | public double OriginX { get; set; } |
| OriginY | public | fps-world/GameSession.cs:1080 | 9 | 3 | public double OriginY { get; set; } |
| All | public | fps-world/LoadoutCatalog.cs:12 | 60 | 20 | public static IReadOnlyList<CharacterDefinition> All { get; } = Array.AsReadOnly(new[] |
| EffectImplemented | public | fps-world/SkillBlueprintCatalog.cs:35 | 3 | 2 | public bool EffectImplemented => SkillBlueprintCatalog.IsImplemented(SkillId); |
| Items | private | fps-world/SkillBlueprintCatalog.cs:50 | 2 | 1 | private static readonly IReadOnlyList<SkillBlueprint> Items = |
| Blueprints | public | fps-world/SkillBlueprintCatalog.cs:100 | 8 | 2 | public static IReadOnlyList<SkillBlueprint> Blueprints => Items; |
| Implemented | private | fps-world/SkillBlueprintCatalog.cs:102 | 2 | 1 | private static readonly HashSet<string> Implemented = new(StringComparer.Ordinal) |
| Profile | public | fps-world/SkillCatalog.cs:74 | 21 | 3 | public SkillProfile Profile => SkillCatalog.Classify(DemandLines); |
| OutputShape | public | fps-world/SkillCatalog.cs:76 | 4 | 2 | public string OutputShape => Profile.Shape; |
| KnownShapes | private | fps-world/SkillCatalog.cs:97 | 2 | 1 | private static readonly string[] KnownShapes = ["圆", "方", "长", "三角"]; |
| Definitions | private | fps-world/SkillCatalog.cs:102 | 2 | 1 | private static readonly IReadOnlyList<SkillDefinition> Definitions = |
| StartingSkills | public | fps-world/SkillCatalog.cs:194 | 11 | 3 | public static IReadOnlyList<SkillDefinition> StartingSkills => Definitions; |
| PresetDefinitions | private | fps-world/WorkbenchCatalog.cs:38 | 3 | 1 | private static readonly IReadOnlyList<WorkbenchPresetDefinition> PresetDefinitions = |
| Presets | public | fps-world/WorkbenchCatalog.cs:85 | 11 | 3 | public static IReadOnlyList<WorkbenchPresetDefinition> Presets => PresetDefinitions; |
| IsValid | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:119 | 4 | 3 | public bool IsValid => Zone.HasValue ^ Workbench.HasValue; |
| WorldId | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:428 | 28 | 7 | public V3WorldId WorldId { get; } = worldId; |
| WorldVersion | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:429 | 21 | 11 | public int WorldVersion { get; } = worldVersion; |
| SessionRevision | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:430 | 40 | 5 | public long SessionRevision { get; } = sessionRevision; |
| SchedulerTick | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:431 | 24 | 9 | public int SchedulerTick { get; } = schedulerTick; |
| Reason | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:432 | 41 | 14 | public string Reason { get; } = reason; |
| Major | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:438 | 1 | 1 | public const int Major = 1; |
| Minor | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:439 | 1 | 1 | public const int Minor = 0; |
| Patch | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:440 | 1 | 1 | public const int Patch = 10; |
| Version | public | v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:441 | 140 | 30 | public const string Version = "1.0.0-preview.20"; |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:29 | 247 | 39 | public string Kind => "ExecutionBound"; |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:35 | 247 | 39 | public string Kind => "ExecutionDelivered"; |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:44 | 247 | 39 | public string Kind => "AttemptSucceeded"; |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:51 | 247 | 39 | public string Kind => "QueueEnqueued"; |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:66 | 247 | 39 | public string Kind => "WorkbenchOperationApplied"; |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:80 | 247 | 39 | public string Kind => "QueueResultProduced"; |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:86 | 247 | 39 | public string Kind => "QueueResultConsumed"; |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:99 | 247 | 39 | public string Kind => "QueueCancelled"; |
| CancelledJarCount | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:101 | 1 | 1 | public int CancelledJarCount => Queues.Sum(queue => queue.Count); |
| DiscardedPendingResultCount | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:102 | 1 | 1 | public int DiscardedPendingResultCount => Queues.Sum(queue => queue.PendingResultsRemoved); |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:108 | 247 | 39 | public string Kind => "OrderFulfilled"; |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:119 | 247 | 39 | public string Kind => "WorkbenchAttached"; |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:128 | 247 | 39 | public string Kind => "WorkbenchDetached"; |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:143 | 247 | 39 | public string Kind => "GateOpened"; |
| _facts | private | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:171 | 7 | 2 | private readonly List<ICommitFact> _facts; |
| _factView | private | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:172 | 3 | 1 | private readonly IReadOnlyList<ICommitFact> _factView; |
| Identity | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:190 | 49 | 15 | public CommitIdentity Identity { get; } |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:192 | 247 | 39 | public TransitionKind Kind { get; } |
| ExecutionId | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:194 | 439 | 44 | public int? ExecutionId { get; } |
| Facts | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:196 | 54 | 19 | public IReadOnlyList<ICommitFact> Facts => _factView; |
| ChangedZones | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:198 | 33 | 12 | public IReadOnlyList<ZoneCommitInfo> ChangedZones { get; } |
| ChangedQueues | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:201 | 11 | 5 | public IReadOnlyList<QueueVersionInfo> ChangedQueues { get; } |
| RequiresRecovery | public | v3/src/JarSystem.V3.Core/Domain/CommitEnvelope.cs:246 | 3 | 3 | public bool RequiresRecovery => true; |
| Ops | public | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:105 | 14 | 5 | public IReadOnlyList<PrimitiveOp> Ops { get; } |
| Candidates | public | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:107 | 7 | 2 | public IReadOnlyList<FactCandidate> Candidates { get; } |
| Partial | public | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:109 | 17 | 6 | public bool Partial { get; } |
| StopReason | public | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:111 | 20 | 6 | public StopReason StopReason { get; } |
| ReadDependencies | public | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:113 | 12 | 3 | public IReadOnlyList<ReadDependency> ReadDependencies { get; } |
| Empty | public | v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:115 | 596 | 81 | public static ExpansionResult Empty { get; } = new( |
| _intents | private | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:27 | 3 | 1 | private readonly List<BusinessIntent> _intents = []; |
| _expansions | private | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:28 | 4 | 1 | private readonly List<ExpansionResult> _expansions = []; |
| _factDrafts | private | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:29 | 3 | 1 | private readonly List<FactDraft> _factDrafts = []; |
| _readDependencies | private | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:30 | 3 | 1 | private readonly HashSet<ReadDependency> _readDependencies = []; |
| _intentsView | private | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:31 | 3 | 1 | private readonly ReadOnlyCollection<BusinessIntent> _intentsView; |
| _expansionsView | private | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:32 | 3 | 1 | private readonly ReadOnlyCollection<ExpansionResult> _expansionsView; |
| _factDraftsView | private | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:33 | 3 | 1 | private readonly ReadOnlyCollection<FactDraft> _factDraftsView; |
| IncarnationId | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:53 | 21 | 6 | public WorldIncarnationId IncarnationId { get; } |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:55 | 247 | 39 | public TransitionKind Kind { get; } |
| LogicalActionId | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:57 | 7 | 6 | public string LogicalActionId { get; } |
| Phase | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:59 | 55 | 17 | public LedgerPhase Phase { get; private set; } = LedgerPhase.Describing; |
| Intents | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:61 | 5 | 3 | public IReadOnlyList<BusinessIntent> Intents => _intentsView; |
| Expansions | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:63 | 4 | 3 | public IReadOnlyList<ExpansionResult> Expansions => _expansionsView; |
| FactDrafts | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:65 | 2 | 2 | public IReadOnlyList<FactDraft> FactDrafts => _factDraftsView; |
| ReadDependencies | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:67 | 12 | 3 | public IReadOnlySet<ReadDependency> ReadDependencies => _readDependencies.ToFrozenSet(); |
| PlannedExecutionId | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:70 | 3 | 1 | public int? PlannedExecutionId { get; private set; } |
| Rejection | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:72 | 63 | 22 | public WorldCommandResult? Rejection { get; private set; } |
| FaultRecordId | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:74 | 2 | 1 | public long? FaultRecordId { get; private set; } |
| PlannedPrimitives | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:77 | 4 | 4 | public int PlannedPrimitives => _expansions.Sum(expansion => expansion.Ops.Count); |
| AppliedPrimitives | public | v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:80 | 5 | 4 | public int AppliedPrimitives { get; private set; } |
| Id | public | v3/src/JarSystem.V3.Core/Domain/Jar.cs:22 | 380 | 44 | public JarId Id { get; } |
| Type | public | v3/src/JarSystem.V3.Core/Domain/Jar.cs:24 | 323 | 49 | public JarType Type { get; internal set; } |
| ExecutionId | public | v3/src/JarSystem.V3.Core/Domain/Jar.cs:26 | 439 | 44 | public int? ExecutionId { get; internal set; } |
| IsOccupied | public | v3/src/JarSystem.V3.Core/Domain/Jar.cs:28 | 3 | 2 | public bool IsOccupied => ExecutionId is not null; |
| TypeId | public | v3/src/JarSystem.V3.Core/Domain/JarType.cs:16 | 50 | 13 | public JarTypeId TypeId { get; } |
| Shape | public | v3/src/JarSystem.V3.Core/Domain/JarType.cs:19 | 296 | 50 | public ShapeId Shape => (ShapeId)TypeId; |
| Liquid | public | v3/src/JarSystem.V3.Core/Domain/JarType.cs:21 | 199 | 46 | public LiquidMark Liquid { get; init; } |
| IsEmpty | public | v3/src/JarSystem.V3.Core/Domain/JarType.cs:23 | 12 | 5 | public bool IsEmpty => Liquid == LiquidMark.Empty; |
| HasLiquid | public | v3/src/JarSystem.V3.Core/Domain/JarType.cs:25 | 2 | 2 | public bool HasLiquid => Liquid != LiquidMark.Empty; |
| Value | public | v3/src/JarSystem.V3.Core/Domain/JarTypeId.cs:16 | 275 | 43 | public int Value { get; } |
| Id | public | v3/src/JarSystem.V3.Core/Domain/ShapeId.cs:40 | 380 | 44 | public int Id { get; } |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/ShapeId.cs:43 | 247 | 39 | public JarShapeKind Kind => (JarShapeKind)Id; |
| Value | public | v3/src/JarSystem.V3.Core/Domain/ShapeId.cs:46 | 275 | 43 | public string Value => Id switch |
| Changed | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:11 | 33 | 9 | internal Action? Changed; |
| OwnerZone | internal | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:13 | 24 | 7 | internal Zone? OwnerZone { get; set; } |
| _jars | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:15 | 61 | 8 | private readonly List<Jar> _jars = []; |
| _jarsView | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:16 | 6 | 2 | private readonly ReadOnlyCollection<Jar> _jarsView; |
| _mainTypeIds | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:17 | 9 | 1 | private readonly List<JarTypeId> _mainTypeIds; |
| _mainTypeIdsView | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:18 | 3 | 1 | private readonly ReadOnlyCollection<JarTypeId> _mainTypeIdsView; |
| _extraTypeIds | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:19 | 7 | 1 | private readonly List<JarTypeId> _extraTypeIds; |
| _extraTypeIdsView | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:20 | 3 | 1 | private readonly ReadOnlyCollection<JarTypeId> _extraTypeIdsView; |
| _mainSet | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:21 | 5 | 1 | private readonly HashSet<JarTypeId> _mainSet; |
| _extraSet | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:22 | 5 | 1 | private readonly HashSet<JarTypeId> _extraSet; |
| _legacyMainShapesView | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:23 | 3 | 1 | private readonly IReadOnlyList<ShapeId> _legacyMainShapesView; |
| _legacyExtraShapesView | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:24 | 3 | 1 | private readonly IReadOnlyList<ShapeId> _legacyExtraShapesView; |
| _acceptedLiquids | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:25 | 12 | 2 | private readonly HashSet<LiquidMark> _acceptedLiquids; |
| _acceptedLiquidsView | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:26 | 6 | 2 | private readonly ReadOnlySet<LiquidMark> _acceptedLiquidsView; |
| _storedLiquidType | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:27 | 10 | 1 | private LiquidMark _storedLiquidType; |
| _storedLiquidCount | private | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:28 | 14 | 1 | private int _storedLiquidCount; |
| Id | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:136 | 380 | 44 | public WorkbenchId Id { get; } |
| JarCapacity | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:138 | 93 | 38 | public int JarCapacity { get; } |
| LiquidCapacity | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:140 | 83 | 33 | public int LiquidCapacity { get; } |
| OperationQueue | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:143 | 118 | 23 | public WorkbenchOperationQueue OperationQueue { get; } |
| Jars | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:145 | 321 | 57 | public IReadOnlyList<Jar> Jars => _jarsView; |
| MainTypeIds | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:148 | 8 | 4 | public IReadOnlyList<JarTypeId> MainTypeIds => _mainTypeIdsView; |
| ExtraTypeIds | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:151 | 8 | 4 | public IReadOnlyList<JarTypeId> ExtraTypeIds => _extraTypeIdsView; |
| MainShapes | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:154 | 47 | 27 | public IReadOnlyList<ShapeId> MainShapes => _legacyMainShapesView; |
| ExtraShapes | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:157 | 42 | 24 | public IReadOnlyList<ShapeId> ExtraShapes => _legacyExtraShapesView; |
| AcceptedLiquids | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:159 | 65 | 31 | public IReadOnlySet<LiquidMark> AcceptedLiquids => _acceptedLiquidsView; |
| StoredLiquidType | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:161 | 96 | 32 | public LiquidMark StoredLiquidType => _storedLiquidType; |
| StoredLiquidCount | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:163 | 150 | 43 | public int StoredLiquidCount => _storedLiquidCount; |
| ReservedLiquidCount | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:382 | 95 | 25 | public int ReservedLiquidCount => _liquidReservations.Values.Sum(); |
| AvailableLiquidCount | public | v3/src/JarSystem.V3.Core/Domain/Workbench.cs:385 | 33 | 14 | public int AvailableLiquidCount => Math.Max(0, StoredLiquidCount - ReservedLiquidCount); |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperation.cs:25 | 247 | 39 | public WorkbenchOperationKind Kind { get; } |
| TargetTypeId | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperation.cs:27 | 7 | 3 | public JarTypeId? TargetTypeId { get; } |
| TargetShape | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperation.cs:30 | 2 | 2 | public ShapeId? TargetShape => TargetTypeId is { } typeId ? (ShapeId)typeId : null; |
| _workbench | private | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:73 | 6 | 1 | private readonly Workbench _workbench; |
| _entries | private | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:74 | 12 | 1 | private readonly List<WorkbenchQueueEntry> _entries = []; |
| _entriesView | private | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:75 | 3 | 1 | private readonly ReadOnlyCollection<WorkbenchQueueEntry> _entriesView; |
| _version | private | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:77 | 3 | 1 | private long _version; |
| Version | internal | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:80 | 140 | 30 | internal long Version => _version; |
| Changed | internal | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:83 | 33 | 9 | internal Action? Changed { get; set; } |
| Entries | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:98 | 39 | 14 | public IReadOnlyList<WorkbenchQueueEntry> Entries => _entriesView; |
| Count | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:100 | 589 | 71 | public int Count => _entries.Count; |
| Head | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:102 | 9 | 6 | public WorkbenchQueueEntry? Head => _entries.Count == 0 ? null : _entries[0]; |
| HasPendingResults | internal | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:110 | 3 | 3 | internal bool HasPendingResults => _results.Count > 0; |
| PendingResultCount | public | v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:112 | 31 | 16 | public int PendingResultCount => _results.Count; |
| _executionCounter | private | v3/src/JarSystem.V3.Core/Domain/World.cs:24 | 5 | 1 | private int _executionCounter; |
| _changeCounter | private | v3/src/JarSystem.V3.Core/Domain/World.cs:25 | 3 | 1 | private int _changeCounter; |
| _commandDepth | private | v3/src/JarSystem.V3.Core/Domain/World.cs:26 | 4 | 1 | private int _commandDepth; |
| _observerDepth | private | v3/src/JarSystem.V3.Core/Domain/World.cs:27 | 6 | 1 | private int _observerDepth; |
| _sealed | private | v3/src/JarSystem.V3.Core/Domain/World.cs:28 | 8 | 1 | private bool _sealed; |
| _commitFaulted | private | v3/src/JarSystem.V3.Core/Domain/World.cs:29 | 6 | 1 | private bool _commitFaulted; |
| _activeScope | private | v3/src/JarSystem.V3.Core/Domain/World.cs:30 | 4 | 1 | private WorldTransitionScope? _activeScope; |
| _commitCounter | private | v3/src/JarSystem.V3.Core/Domain/World.cs:31 | 11 | 1 | private long _commitCounter; |
| _lastCommit | private | v3/src/JarSystem.V3.Core/Domain/World.cs:32 | 3 | 1 | private CommitEnvelope? _lastCommit; |
| _commitEnvelopes | private | v3/src/JarSystem.V3.Core/Domain/World.cs:33 | 5 | 1 | private readonly List<CommitEnvelope> _commitEnvelopes = []; |
| _commitFaults | private | v3/src/JarSystem.V3.Core/Domain/World.cs:34 | 4 | 1 | private readonly List<CommitFaultRecord> _commitFaults = []; |
| _commitObservers | private | v3/src/JarSystem.V3.Core/Domain/World.cs:35 | 13 | 1 | private IWorldCommitObserver[] _commitObservers = []; |
| _commitParticipants | private | v3/src/JarSystem.V3.Core/Domain/World.cs:36 | 4 | 1 | private readonly List<ICommitParticipant> _commitParticipants = []; |
| CommitErrorLogLimit | private | v3/src/JarSystem.V3.Core/Domain/World.cs:38 | 2 | 1 | private const int CommitErrorLogLimit = 16; |
| _commitObserverErrors | private | v3/src/JarSystem.V3.Core/Domain/World.cs:39 | 5 | 1 | private readonly List<string> _commitObserverErrors = []; |
| _commitSnapshotErrors | private | v3/src/JarSystem.V3.Core/Domain/World.cs:40 | 3 | 1 | private readonly List<string> _commitSnapshotErrors = []; |
| _commitObserverErrorCount | private | v3/src/JarSystem.V3.Core/Domain/World.cs:41 | 4 | 1 | private int _commitObserverErrorCount; |
| _commitSnapshotErrorCount | private | v3/src/JarSystem.V3.Core/Domain/World.cs:42 | 3 | 1 | private int _commitSnapshotErrorCount; |
| _commitSkippedObserverCount | private | v3/src/JarSystem.V3.Core/Domain/World.cs:43 | 3 | 1 | private int _commitSkippedObserverCount; |
| _routeA | private | v3/src/JarSystem.V3.Core/Domain/World.cs:47 | 3 | 1 | private readonly Zone[] _routeA; |
| _routeB | private | v3/src/JarSystem.V3.Core/Domain/World.cs:48 | 3 | 1 | private readonly Zone[] _routeB; |
| _routeAView | private | v3/src/JarSystem.V3.Core/Domain/World.cs:49 | 4 | 1 | private readonly IReadOnlyList<Zone> _routeAView; |
| _routeBView | private | v3/src/JarSystem.V3.Core/Domain/World.cs:50 | 4 | 1 | private readonly IReadOnlyList<Zone> _routeBView; |
| _additionalJarTypeIds | private | v3/src/JarSystem.V3.Core/Domain/World.cs:51 | 3 | 1 | private readonly HashSet<JarTypeId> _additionalJarTypeIds; |
| KnownShapeIds | public | v3/src/JarSystem.V3.Core/Domain/World.cs:169 | 2 | 2 | public IReadOnlySet<ShapeId> KnownShapeIds => |
| Resource | public | v3/src/JarSystem.V3.Core/Domain/World.cs:172 | 588 | 60 | public Zone Resource { get; } |
| Main | public | v3/src/JarSystem.V3.Core/Domain/World.cs:174 | 651 | 59 | public Zone Main { get; } |
| Secondary | public | v3/src/JarSystem.V3.Core/Domain/World.cs:176 | 432 | 61 | public Zone Secondary { get; } |
| Order | public | v3/src/JarSystem.V3.Core/Domain/World.cs:178 | 94 | 22 | public Zone Order { get; } |
| IncarnationId | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:181 | 21 | 6 | internal WorldIncarnationId IncarnationId { get; } |
| IsSealed | public | v3/src/JarSystem.V3.Core/Domain/World.cs:184 | 13 | 8 | public bool IsSealed => _sealed; |
| LastCommit | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:187 | 60 | 15 | internal CommitEnvelope? LastCommit => _lastCommit; |
| CommitEnvelopes | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:190 | 15 | 7 | internal IReadOnlyList<CommitEnvelope> CommitEnvelopes => _commitEnvelopes; |
| CommitFaults | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:193 | 28 | 9 | internal IReadOnlyList<CommitFaultRecord> CommitFaults => _commitFaults; |
| IsCommitFaulted | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:195 | 44 | 10 | internal bool IsCommitFaulted => _commitFaulted; |
| KnownWorkbenches | public | v3/src/JarSystem.V3.Core/Domain/World.cs:198 | 4 | 2 | public IReadOnlyList<Workbench> KnownWorkbenches => _knownWorkbenches.Values.ToArray(); |
| LastCommand | public | v3/src/JarSystem.V3.Core/Domain/World.cs:244 | 3 | 2 | public WorldCommandResult LastCommand { get; private set; } |
| CommitParticipants | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:632 | 1 | 1 | internal IReadOnlyList<ICommitParticipant> CommitParticipants => _commitParticipants.ToArray(); |
| CommitObserverErrors | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:688 | 6 | 4 | internal IReadOnlyList<string> CommitObserverErrors => |
| CommitSnapshotErrors | internal | v3/src/JarSystem.V3.Core/Domain/World.cs:713 | 1 | 1 | internal IReadOnlyList<string> CommitSnapshotErrors => |
| WantsSnapshot | public | v3/src/JarSystem.V3.Core/Domain/World.cs:911 | 12 | 6 | public bool WantsSnapshot => true; |
| _world | private | v3/src/JarSystem.V3.Core/Domain/World.cs:940 | 153 | 5 | private World? _world = world; |
| RouteA | public | v3/src/JarSystem.V3.Core/Domain/World.cs:1606 | 8 | 3 | public IReadOnlyList<Zone> RouteA => _routeAView; |
| RouteB | public | v3/src/JarSystem.V3.Core/Domain/World.cs:1609 | 7 | 2 | public IReadOnlyList<Zone> RouteB => _routeBView; |
| Version | public | v3/src/JarSystem.V3.Core/Domain/World.cs:1626 | 140 | 30 | public int Version => _changeCounter; |
| Rejected | public | v3/src/JarSystem.V3.Core/Domain/WorldCommandResult.cs:28 | 25 | 6 | public bool Rejected => !Accepted; |
| _changedSet | private | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:39 | 2 | 1 | private readonly HashSet<Zone> _changedSet = new(ReferenceEqualityComparer.Instance); |
| _changed | private | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:40 | 3 | 1 | private readonly List<Zone> _changed = []; |
| _changedView | private | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:41 | 3 | 1 | private readonly ReadOnlyCollection<Zone> _changedView; |
| _facts | private | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:42 | 7 | 2 | private readonly List<ICommitFact> _facts = []; |
| _factsView | private | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:43 | 3 | 1 | private readonly ReadOnlyCollection<ICommitFact> _factsView; |
| _queueChanges | private | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:44 | 4 | 1 | private readonly List<WorkbenchOperationQueue> _queueChanges = []; |
| _queueChangesView | private | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:45 | 3 | 1 | private readonly ReadOnlyCollection<WorkbenchOperationQueue> _queueChangesView; |
| _executionId | private | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:47 | 40 | 2 | private int? _executionId; |
| _executionIdAssigned | private | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:48 | 3 | 1 | private bool _executionIdAssigned; |
| Kind | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:62 | 247 | 39 | public TransitionKind Kind { get; } |
| CandidateCommitId | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:65 | 10 | 4 | public long CandidateCommitId { get; } |
| Ledger | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:68 | 19 | 4 | public IntentLedger Ledger { get; } |
| ExecutionId | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:70 | 439 | 44 | public int? ExecutionId => _executionId; |
| HasAssignedExecutionId | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:73 | 5 | 2 | public bool HasAssignedExecutionId => _executionIdAssigned; |
| IsCommitted | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:75 | 6 | 1 | public bool IsCommitted { get; private set; } |
| ChangedZones | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:77 | 33 | 12 | public IReadOnlyCollection<Zone> ChangedZones => _changedView; |
| QueueChanges | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:80 | 7 | 3 | public IReadOnlyList<WorkbenchOperationQueue> QueueChanges => _queueChangesView; |
| Facts | public | v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:83 | 54 | 19 | public IReadOnlyList<ICommitFact> Facts => _factsView; |
| Changed | internal | v3/src/JarSystem.V3.Core/Domain/Zone.cs:32 | 33 | 9 | internal Action? Changed; |
| _jars | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:34 | 61 | 8 | private readonly List<Jar> _jars = []; |
| _jarsView | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:35 | 6 | 2 | private readonly ReadOnlyCollection<Jar> _jarsView; |
| _jarCapacity | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:38 | 3 | 1 | private readonly int _jarCapacity; |
| _liquidCapacity | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:39 | 3 | 1 | private readonly int _liquidCapacity; |
| _acceptedLiquids | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:40 | 12 | 2 | private readonly HashSet<LiquidMark> _acceptedLiquids; |
| _acceptedLiquidsView | private | v3/src/JarSystem.V3.Core/Domain/Zone.cs:41 | 6 | 2 | private readonly ReadOnlySet<LiquidMark> _acceptedLiquidsView; |
| Name | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:101 | 196 | 32 | public string Name { get; } |
| IsWorkbenchSlot | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:104 | 35 | 7 | public bool IsWorkbenchSlot { get; } |
| Workbench | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:106 | 470 | 56 | public Workbench? Workbench { get; private set; } |
| WorkbenchId | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:112 | 123 | 27 | public WorkbenchId? WorkbenchId => Workbench?.Id; |
| Generation | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:115 | 41 | 13 | public int Generation { get; private set; } |
| Slot | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:121 | 28 | 9 | public SlotState Slot => |
| Jars | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:201 | 321 | 57 | public IReadOnlyList<Jar> Jars => Workbench?.Jars ?? _jarsView; |
| JarCapacity | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:203 | 93 | 38 | public int JarCapacity => Workbench?.JarCapacity ?? _jarCapacity; |
| LiquidCapacity | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:205 | 83 | 33 | public int LiquidCapacity => Workbench?.LiquidCapacity ?? _liquidCapacity; |
| AcceptedLiquids | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:207 | 65 | 31 | public IReadOnlySet<LiquidMark> AcceptedLiquids => |
| StoredLiquidType | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:211 | 96 | 32 | public LiquidMark StoredLiquidType => Workbench?.StoredLiquidType ?? |
| StoredLiquidCount | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:215 | 150 | 43 | public int StoredLiquidCount => Workbench?.StoredLiquidCount ?? _storedLiquids.Values.Sum(); |
| ReservedLiquidCount | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:245 | 95 | 25 | public int ReservedLiquidCount => Workbench?.ReservedLiquidCount ?? _liquidReservations.Values.Sum(); |
| AvailableLiquidCount | public | v3/src/JarSystem.V3.Core/Domain/Zone.cs:297 | 33 | 14 | public int AvailableLiquidCount => Math.Max(0, StoredLiquidCount - ReservedLiquidCount); |
| _world | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:115 | 153 | 5 | private readonly World _world; |
| _order | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:116 | 11 | 1 | private readonly OrderDemand _order; |
| _model | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:117 | 5 | 1 | private readonly ModelWorld _model; |
| _plan | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:118 | 14 | 1 | private readonly ModelPlan _plan; |
| _rulePath | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:119 | 5 | 1 | private readonly ModelFeasibilityPath _rulePath; |
| _locked | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:120 | 18 | 1 | private readonly List<Jar> _locked; |
| _lockedView | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:121 | 3 | 1 | private readonly ReadOnlyCollection<Jar> _lockedView; |
| _linkedLineages | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:125 | 3 | 1 | private readonly HashSet<ModelJarLineage> _linkedLineages = |
| _operated | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:127 | 8 | 1 | private readonly HashSet<Jar> _operated; |
| _terminalReservationChanges | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:129 | 8 | 1 | private readonly List<LiquidReservationChange> _terminalReservationChanges = []; |
| _terminalJarLockChanges | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:130 | 9 | 1 | private readonly List<JarLockChange> _terminalJarLockChanges = []; |
| _terminalQueueCancellationChanges | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:131 | 8 | 1 | private readonly List<QueueCancellationChange> _terminalQueueCancellationChanges = []; |
| _stages | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:133 | 7 | 1 | private readonly IReadOnlyList<ModelStage> _stages; |
| _stageIndex | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:134 | 11 | 1 | private int _stageIndex; |
| _stageOk | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:135 | 3 | 1 | private bool _stageOk = true; |
| _events | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:136 | 18 | 3 | private readonly List<ExecutionEvent> _events; |
| _eventsView | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:137 | 3 | 1 | private readonly ReadOnlyCollection<ExecutionEvent> _eventsView; |
| _stageChecks | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:138 | 6 | 1 | private readonly List<ExecutionStepCheck> _stageChecks = []; |
| _observerErrors | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:139 | 9 | 2 | private readonly List<Exception> _observerErrors = []; |
| _observerErrorsView | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:140 | 3 | 1 | private readonly ReadOnlyCollection<Exception> _observerErrorsView; |
| _onEvent | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:141 | 3 | 1 | private readonly Action<ExecutionEvent>? _onEvent; |
| _state | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:142 | 32 | 1 | private ExecutionState _state; |
| _executionId | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:143 | 40 | 2 | private int? _executionId; |
| _delivered | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:144 | 5 | 1 | private int _delivered; |
| _stepCount | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:145 | 4 | 1 | private int _stepCount; |
| _actualCost | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:146 | 3 | 1 | private int _actualCost; |
| _notifying | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:147 | 9 | 2 | private bool _notifying; |
| _nextAction | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:148 | 11 | 1 | private int _nextAction; |
| _pendingOperation | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:149 | 18 | 1 | private WorkbenchAction? _pendingOperation; |
| _pendingSource | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:150 | 17 | 1 | private Jar? _pendingSource; |
| _pendingWorkbenchOperation | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:151 | 11 | 1 | private WorkbenchOperation? _pendingWorkbenchOperation; |
| State | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:264 | 172 | 30 | public ExecutionState State => _state; |
| Plan | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:266 | 8 | 4 | public ModelPlan Plan => _plan; |
| RulePath | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:269 | 2 | 2 | public ModelFeasibilityPath RulePath => _rulePath; |
| PreviewModel | internal | v3/src/JarSystem.V3.Core/Solving/Execution.cs:272 | 2 | 2 | internal ModelWorld PreviewModel => _model; |
| Events | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:282 | 140 | 19 | public IReadOnlyList<ExecutionEvent> Events => _eventsView; |
| ObserverErrors | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:285 | 9 | 6 | public IReadOnlyList<Exception> ObserverErrors => _observerErrorsView; |
| StepCount | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:288 | 10 | 7 | public int StepCount => _stepCount; |
| EventCount | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:291 | 10 | 8 | public int EventCount => _events.Count; |
| ActualCost | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:298 | 20 | 9 | public int ActualCost => _actualCost; |
| LockedJars | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:300 | 18 | 8 | public IReadOnlyList<Jar> LockedJars => _lockedView; |
| ExecutionId | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:302 | 439 | 44 | public int? ExecutionId => _executionId; |
| PendingWorkbenchZone | internal | v3/src/JarSystem.V3.Core/Solving/Execution.cs:304 | 3 | 3 | internal Zone? PendingWorkbenchZone => |
| DeliveredJars | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:307 | 33 | 12 | public int DeliveredJars => _delivered; |
| TotalJars | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:309 | 32 | 18 | public int TotalJars => _order.TotalJars; |
| StageIndex | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:312 | 14 | 5 | public int StageIndex => _stageIndex; |
| StageName | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:315 | 6 | 5 | public string StageName => _stageIndex < _stages.Count ? _stages[_stageIndex].Name : "完成"; |
| StageOk | public | v3/src/JarSystem.V3.Core/Solving/Execution.cs:318 | 9 | 5 | public bool StageOk => _stageOk; |
| IsTerminal | private | v3/src/JarSystem.V3.Core/Solving/Execution.cs:1989 | 16 | 2 | private bool IsTerminal => _state is ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed or ExecutionState.Faulted; |
| GateIndex | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:36 | 15 | 6 | public int GateIndex { get; } |
| From | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:37 | 29 | 10 | public string From { get; } |
| To | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:38 | 14 | 2 | public string To { get; } |
| LiquidType | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:40 | 36 | 11 | public LiquidMark LiquidType { get; } |
| LiquidCount | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:41 | 70 | 15 | public int LiquidCount { get; } |
| Actions | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:85 | 29 | 10 | public IReadOnlyList<ModelAction> Actions { get; } |
| Cost | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:87 | 34 | 9 | public int Cost { get; } |
| GateCount | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:89 | 2 | 1 | public int GateCount => Actions.Count(static action => action is GateAction); |
| OperationCount | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelAction.cs:91 | 2 | 1 | public int OperationCount => Actions.Count(static action => action is WorkbenchAction); |
| _jars | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:23 | 61 | 8 | private readonly ModelJarLineage[] _jars; |
| Jars | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:65 | 321 | 57 | public IReadOnlyList<ModelJarLineage> Jars { get; } |
| Operations | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:67 | 14 | 4 | public IReadOnlyList<ModelJarLineage> Operations { get; } |
| LastWorkbenchZone | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:69 | 7 | 2 | public int LastWorkbenchZone { get; } |
| Cost | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:70 | 34 | 9 | public int Cost { get; } |
| Signature | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:71 | 51 | 8 | public string Signature { get; } |
| Paths | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:317 | 35 | 8 | public IReadOnlyList<ModelFeasibilityPath> Paths { get; } |
| IsComplete | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:318 | 13 | 5 | public bool IsComplete { get; } |
| Rejection | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:319 | 63 | 22 | public string? Rejection { get; } |
| CanBeFeasible | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityPlanner.cs:320 | 2 | 2 | public bool CanBeFeasible => Paths.Count > 0; |
| Target | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:19 | 41 | 11 | public JarType Target { get; } |
| Count | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:20 | 589 | 71 | public int Count { get; } |
| Alternatives | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:21 | 18 | 5 | public IReadOnlyList<ModelJarLineage> Alternatives { get; } |
| Zone | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:43 | 406 | 55 | public int Zone { get; } |
| JarCapacity | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:44 | 93 | 38 | public int JarCapacity { get; } |
| LiquidCapacity | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:45 | 83 | 33 | public int LiquidCapacity { get; } |
| StoredLiquidType | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:46 | 96 | 32 | public LiquidMark StoredLiquidType { get; } |
| AcceptedLiquids | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:47 | 65 | 31 | public IReadOnlySet<LiquidMark> AcceptedLiquids { get; } |
| HelperDrainAlternatives | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:48 | 15 | 5 | public IReadOnlyList<ModelJarLineage> HelperDrainAlternatives { get; } |
| MaximumHelperCount | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:51 | 3 | 3 | public int MaximumHelperCount => JarCapacity; |
| OrderType | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:78 | 264 | 42 | public OrderType OrderType { get; } |
| FinalWorkbenchZone | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:79 | 17 | 4 | public int FinalWorkbenchZone { get; } |
| FinalWorkbenchJarCapacity | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:80 | 2 | 1 | public int FinalWorkbenchJarCapacity { get; } |
| DemandGroups | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:81 | 29 | 5 | public IReadOnlyList<ModelDemandRuleGroup> DemandGroups { get; } |
| Workbenches | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:82 | 86 | 18 | public IReadOnlyList<ModelWorkbenchRuleSpace> Workbenches { get; } |
| Rejection | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:83 | 63 | 22 | public string? Rejection { get; } |
| IsStructurallyFeasible | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:84 | 8 | 4 | public bool IsStructurallyFeasible => Rejection is null; |
| RequiredJarCount | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:85 | 8 | 4 | public int RequiredJarCount => DemandGroups.Sum(group => group.Count); |
| TotalPruned | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilitySearchMetrics.cs:12 | 5 | 3 | public long TotalPruned => InventoryPruned + SharedInventoryPruned + CapacityPruned + CostBoundPruned; |
| _main | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:15 | 8 | 1 | private readonly HashSet<JarTypeId> _main; |
| _extra | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:16 | 5 | 1 | private readonly HashSet<JarTypeId> _extra; |
| _accepted | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:17 | 3 | 1 | private readonly HashSet<LiquidMark> _accepted; |
| _mainView | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:18 | 3 | 1 | private readonly ReadOnlySet<JarTypeId> _mainView; |
| _extraView | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:19 | 3 | 1 | private readonly ReadOnlySet<JarTypeId> _extraView; |
| _acceptedView | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:20 | 3 | 1 | private readonly ReadOnlySet<LiquidMark> _acceptedView; |
| _legacyMainView | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:21 | 3 | 1 | private readonly IReadOnlySet<ShapeId> _legacyMainView; |
| _legacyExtraView | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:22 | 3 | 1 | private readonly IReadOnlySet<ShapeId> _legacyExtraView; |
| JarCapacity | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:63 | 93 | 38 | public int JarCapacity { get; } |
| LiquidCapacity | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:65 | 83 | 33 | public int LiquidCapacity { get; } |
| MainTypeIds | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:67 | 8 | 4 | public IReadOnlySet<JarTypeId> MainTypeIds => _mainView; |
| ExtraTypeIds | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:69 | 8 | 4 | public IReadOnlySet<JarTypeId> ExtraTypeIds => _extraView; |
| MainShapes | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:72 | 47 | 27 | public IReadOnlySet<ShapeId> MainShapes => _legacyMainView; |
| ExtraShapes | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:75 | 42 | 24 | public IReadOnlySet<ShapeId> ExtraShapes => _legacyExtraView; |
| AcceptedLiquids | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:77 | 65 | 31 | public IReadOnlySet<LiquidMark> AcceptedLiquids => _acceptedView; |
| FromZone | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:138 | 37 | 12 | public int FromZone { get; } |
| ToZone | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:139 | 21 | 9 | public int ToZone { get; } |
| FromName | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:140 | 3 | 2 | public string FromName { get; } |
| ToName | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:141 | 3 | 2 | public string ToName { get; } |
| JarCapacity | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:142 | 93 | 38 | public int JarCapacity { get; } |
| LiquidCapacity | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:143 | 83 | 33 | public int LiquidCapacity { get; } |
| AcceptedLiquids | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:144 | 65 | 31 | public IReadOnlySet<LiquidMark> AcceptedLiquids { get; } |
| ToIsWorkbench | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:145 | 3 | 2 | public bool ToIsWorkbench { get; } |
| FromWorkbenchId | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:148 | 6 | 3 | public WorkbenchId? FromWorkbenchId { get; } |
| ToWorkbenchId | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelPrimitives.cs:151 | 8 | 3 | public WorkbenchId? ToWorkbenchId { get; } |
| Resource | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:13 | 588 | 60 | public const int Resource = 0; |
| Main | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:14 | 651 | 59 | public const int Main = 1; |
| Secondary | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:15 | 432 | 61 | public const int Secondary = 2; |
| Order | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:16 | 94 | 22 | public const int Order = 3; |
| ZoneCount | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:17 | 3 | 1 | public const int ZoneCount = 4; |
| _liquidTypes | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:22 | 9 | 1 | private readonly LiquidMark[] _liquidTypes; |
| _blockedJars | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:26 | 6 | 1 | private readonly int[] _blockedJars; |
| Phase | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelState.cs:51 | 55 | 17 | public int Phase { get; private set; } |
| _initial | private | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:10 | 3 | 1 | private readonly ModelState _initial; |
| Main | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:25 | 651 | 59 | public ModelWorkbench? Main { get; } |
| Secondary | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:27 | 432 | 61 | public ModelWorkbench? Secondary { get; } |
| Route | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:29 | 31 | 11 | public IReadOnlyList<ModelBoundary> Route { get; } |
| Initial | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:33 | 9 | 4 | public ModelState Initial => _initial.Clone(); |
| PhaseCount | public | v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:35 | 1 | 1 | public int PhaseCount => (Route.Count * 2) - 1; |
| RouteWorkbenchIds | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:29 | 3 | 2 | public IReadOnlyList<WorkbenchId?> RouteWorkbenchIds { get; init; } = Array.Empty<WorkbenchId?>(); |
| PredictedCost | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:36 | 49 | 11 | public int PredictedCost { get; init; } = 0; |
| RulePathCount | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:39 | 2 | 1 | public int RulePathCount { get; init; } |
| RuleOptionCount | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:42 | 2 | 1 | public int RuleOptionCount { get; init; } |
| SelectedPath | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:45 | 3 | 2 | public ModelFeasibilityPath? SelectedPath { get; init; } |
| RulePathsComplete | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:48 | 4 | 2 | public bool RulePathsComplete { get; init; } = true; |
| _world | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:74 | 153 | 5 | private readonly World _world; |
| _orders | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:75 | 9 | 1 | private readonly List<OrderDemand> _orders = new(); |
| _ordersView | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:76 | 3 | 1 | private readonly ReadOnlyCollection<OrderDemand> _ordersView; |
| _outcomes | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:77 | 5 | 1 | private readonly List<OrderOutcome> _outcomes = new(); |
| _readouts | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:78 | 8 | 1 | private readonly List<OrderReadout> _readouts = new(); |
| _readoutsView | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:79 | 3 | 1 | private readonly ReadOnlyCollection<OrderReadout> _readoutsView; |
| _feasible | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:80 | 9 | 1 | private readonly HashSet<OrderDemand> _feasible = new(); |
| _events | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:81 | 18 | 3 | private readonly List<MonitorEvent> _events = new(); |
| _tick | private | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:83 | 18 | 2 | private int _tick; |
| Orders | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:100 | 11 | 5 | public IReadOnlyList<OrderDemand> Orders => _ordersView; |
| Readouts | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:102 | 10 | 5 | public IReadOnlyList<OrderReadout> Readouts => _readoutsView; |
| FeasibleOrders | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:104 | 18 | 5 | public IReadOnlyList<OrderDemand> FeasibleOrders => Array.AsReadOnly(_feasible.ToArray()); |
| Tick | public | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:106 | 48 | 14 | public int Tick => _tick; |
| PlanSolves | internal | v3/src/JarSystem.V3.Core/Solving/Monitor.cs:109 | 9 | 2 | internal int PlanSolves { get; private set; } |
| Type | public | v3/src/JarSystem.V3.Core/Solving/OrderDemand.cs:42 | 323 | 49 | public OrderType Type { get; } |
| TotalJars | public | v3/src/JarSystem.V3.Core/Solving/OrderDemand.cs:46 | 32 | 18 | public int TotalJars { get; } |
| Name | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:50 | 196 | 32 | public string Name => $"{OrderLibrary.TierName(Tier)} · {Shape.Value} · {OrderLibrary.LiquidName(Liquid)}"; |
| ShapeOrder | private | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:72 | 2 | 1 | private static readonly JarShapeKind[] ShapeOrder = |
| TemplatePresets | private | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:82 | 2 | 1 | private static readonly IReadOnlyList<OrderTemplate> TemplatePresets = BuildTemplates(); |
| ShapeNames | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:85 | 2 | 2 | public static IReadOnlyList<string> ShapeNames { get; } = |
| Templates | public | v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:89 | 24 | 5 | public static IReadOnlyList<OrderTemplate> Templates => TemplatePresets; |
| _monitor | private | v3/src/JarSystem.V3.Core/Solving/WorldMonitor.cs:14 | 11 | 1 | private readonly Monitor _monitor; |
| Orders | public | v3/src/JarSystem.V3.Core/Solving/WorldMonitor.cs:27 | 11 | 5 | public IReadOnlyList<OrderDemand> Orders => _monitor.Orders; |
| Readouts | public | v3/src/JarSystem.V3.Core/Solving/WorldMonitor.cs:29 | 10 | 5 | public IReadOnlyList<OrderReadout> Readouts => _monitor.Readouts; |
| FeasibleOrders | public | v3/src/JarSystem.V3.Core/Solving/WorldMonitor.cs:31 | 18 | 5 | public IReadOnlyList<OrderDemand> FeasibleOrders => _monitor.FeasibleOrders; |
| Tick | public | v3/src/JarSystem.V3.Core/Solving/WorldMonitor.cs:33 | 48 | 14 | public int Tick => _monitor.Tick; |
| BlockReasons | public | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:18 | 8 | 6 | public IReadOnlyList<string> BlockReasons { get; init; } = Array.Empty<string>(); |
| _world | private | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:31 | 153 | 5 | private readonly World _world; |
| _executions | private | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:32 | 21 | 3 | private readonly List<Execution> _executions = new(); |
| _executionsView | private | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:33 | 3 | 1 | private readonly ReadOnlyCollection<Execution> _executionsView; |
| _trace | private | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:34 | 3 | 1 | private readonly List<SchedulerStep> _trace = new(); |
| _traceView | private | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:35 | 3 | 1 | private readonly ReadOnlyCollection<SchedulerStep> _traceView; |
| Executions | public | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:44 | 20 | 9 | public IReadOnlyList<Execution> Executions => _executionsView; |
| Trace | public | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:45 | 4 | 3 | public IReadOnlyList<SchedulerStep> Trace => _traceView; |
| ActiveCount | public | v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:46 | 3 | 2 | public int ActiveCount => _executions.Count(e => !IsTerminal(e.State)); |
| _world | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:14 | 153 | 5 | private readonly V3Domain.World _world; |
| _shapeCatalog | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:15 | 10 | 2 | private readonly IReadOnlyList<V3ShapeDefinition> _shapeCatalog; |
| _scheduler | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:18 | 5 | 1 | private readonly V3Solving.WorldScheduler _scheduler; |
| _ownerThreadId | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:19 | 4 | 1 | private readonly int _ownerThreadId; |
| _commits | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:26 | 9 | 1 | private readonly List<V3CommitRecord> _commits = []; |
| _commitSubscription | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:27 | 4 | 1 | private IDisposable? _commitSubscription; |
| CommitBufferCapacity | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:28 | 3 | 1 | private const int CommitBufferCapacity = 256; |
| _observerErrors | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:29 | 9 | 2 | private readonly List<string> _observerErrors = []; |
| _disposed | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:30 | 11 | 2 | private bool _disposed; |
| _notifying | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:31 | 9 | 2 | private bool _notifying; |
| _faulted | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:32 | 10 | 1 | private bool _faulted; |
| _schedulerTick | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:33 | 5 | 1 | private int _schedulerTick; |
| _sessionRevision | private | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:34 | 6 | 1 | private long _sessionRevision; |
| ApiVersion | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:92 | 4 | 3 | public static string ApiVersion => V3ApiVersion.Version; |
| Id | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:94 | 380 | 44 | public V3WorldId Id { get; } |
| IsDisposed | public | v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:96 | 4 | 4 | public bool IsDisposed => _disposed; |
| Id | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:59 | 380 | 44 | public required string Id { get; init; } |
| Kind | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:60 | 247 | 39 | public required SupplyProducerKind Kind { get; init; } |
| ResourceType | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:61 | 27 | 2 | public required string ResourceType { get; set; } |
| JarType | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:62 | 278 | 49 | public required V3JarType JarType { get; set; } |
| LiquidType | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:63 | 36 | 11 | public required V3Liquid LiquidType { get; set; } |
| UnitsPerInterval | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:64 | 20 | 3 | public required int UnitsPerInterval { get; set; } |
| IntervalCycles | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:65 | 22 | 3 | public required int IntervalCycles { get; set; } |
| BufferCapacity | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:66 | 17 | 3 | public required int BufferCapacity { get; set; } |
| DeliveryRate | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:67 | 16 | 3 | public required int DeliveryRate { get; set; } |
| Accumulator | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:68 | 18 | 2 | public int Accumulator { get; set; } |
| Paused | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:69 | 10 | 2 | public bool Paused { get; set; } |
| Backpressured | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:70 | 6 | 2 | public bool Backpressured { get; set; } |
| Sequence | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:71 | 15 | 8 | public long Sequence { get; set; } |
| JarBuffer | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:72 | 6 | 1 | public Queue<long> JarBuffer { get; } = new(); |
| LiquidBuffer | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:73 | 4 | 1 | public int LiquidBuffer { get; set; } |
| Produced | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:74 | 6 | 4 | public long Produced { get; set; } |
| Delivered | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:75 | 114 | 29 | public long Delivered { get; set; } |
| Blocked | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:76 | 29 | 11 | public long Blocked { get; set; } |
| LastCommitId | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:77 | 16 | 5 | public long LastCommitId { get; set; } |
| LastDeliveryCycle | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:78 | 5 | 1 | public long? LastDeliveryCycle { get; set; } |
| LastError | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:79 | 8 | 2 | public string? LastError { get; set; } |
| Buffered | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:80 | 14 | 2 | public int Buffered => Kind == SupplyProducerKind.Jar ? JarBuffer.Count : LiquidBuffer; |
| _producers | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:83 | 8 | 1 | private readonly List<Producer> _producers; |
| _shapeCatalog | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:84 | 10 | 2 | private readonly IReadOnlyList<V3ShapeDefinition> _shapeCatalog; |
| _deliveries | private | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:85 | 6 | 1 | private readonly List<SupplyDeliveryRecord> _deliveries = []; |
| SimulationCycle | public | v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:89 | 11 | 3 | public long SimulationCycle { get; private set; } |
| _queue | private | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:13 | 6 | 1 | private readonly BlockingCollection<Action> _queue = new(); |
| _ownerThread | private | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:14 | 13 | 3 | private readonly Thread _ownerThread; |
| _ready | private | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:15 | 4 | 1 | private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously); |
| _lifecycleGate | private | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:16 | 4 | 1 | private readonly object _lifecycleGate = new(); |
| _disposeCompletion | private | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:17 | 5 | 1 | private readonly TaskCompletionSource _disposeCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously); |
| _shutdownCompletion | private | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:18 | 6 | 1 | private readonly TaskCompletionSource _shutdownCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously); |
| _initialOptions | private | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:19 | 5 | 1 | private readonly V3WorldOptions _initialOptions; |
| _session | private | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:21 | 39 | 2 | private V3WorldSession? _session; |
| _supply | private | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:22 | 5 | 1 | private ResourceSupplyEngine? _supply; |
| _disposed | private | v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:23 | 11 | 2 | private bool _disposed; |
| _gate | private | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:24 | 8 | 1 | private readonly object _gate = new(); |
| _dispatcher | private | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:25 | 3 | 1 | private readonly V3SessionDispatcher _dispatcher; |
| _running | private | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:26 | 7 | 1 | private bool _running; |
| _intervalMilliseconds | private | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:27 | 4 | 1 | private int _intervalMilliseconds = 1000; |
| _completedCycles | private | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:28 | 3 | 1 | private long _completedCycles; |
| _lastSchedulerTick | private | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:29 | 3 | 1 | private long? _lastSchedulerTick; |
| _lastWorldVersion | private | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:30 | 3 | 1 | private int? _lastWorldVersion; |
| _lastCycleAt | private | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:31 | 3 | 1 | private DateTimeOffset? _lastCycleAt; |
| _lastError | private | v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:32 | 5 | 1 | private string? _lastError; |
| Commits | public | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:435 | 15 | 2 | public List<CommitInfo> Commits { get; } = []; |
| OnCommit | public | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:437 | 5 | 2 | public Action<CommitInfo>? OnCommit { get; set; } |
| WantsSnapshot | public | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:439 | 12 | 6 | public bool WantsSnapshot => false; |
| WantsSnapshot | public | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:450 | 12 | 6 | public bool WantsSnapshot => false; |
| Commit | public | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:792 | 19 | 6 | public CommitInfo? Commit { get; private set; } |
| Snapshot | public | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:794 | 74 | 17 | public WorldResourceSnapshot? Snapshot { get; private set; } |
| WantsSnapshot | public | v3/tests/JarSystem.V3.Tests/CommitContractTests.cs:796 | 12 | 6 | public bool WantsSnapshot => wantsSnapshot; |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:23 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } |
| ValidateCalls | public | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:25 | 5 | 1 | public int ValidateCalls { get; private set; } |
| ApplyCalls | public | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:27 | 6 | 1 | public int ApplyCalls { get; private set; } |
| Phases | public | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:29 | 4 | 1 | public List<CommitPhase> Phases { get; } = []; |
| Contexts | public | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:31 | 5 | 1 | public List<CommitContext> Contexts { get; } = []; |
| ValidationResult | public | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:33 | 9 | 2 | public WorldCommandResult? ValidationResult { get; set; } |
| ThrowOnApply | public | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:35 | 20 | 3 | public bool ThrowOnApply { get; set; } |
| Name | public | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:37 | 196 | 32 | public string? Name { get; set; } |
| SharedLog | public | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:39 | 4 | 1 | public List<string>? SharedLog { get; set; } |
| OnValidate | public | v3/tests/JarSystem.V3.Tests/CommitParticipantTests.cs:41 | 3 | 1 | public Action<CommitContext>? OnValidate { get; set; } |
| RoundEmpty | private | v3/tests/JarSystem.V3.Tests/CostAccountingTests.cs:20 | 35 | 4 | private static readonly V3JarType RoundEmpty = new("圆", V3Liquid.Empty); |
| ResourceZone | private | v3/tests/JarSystem.V3.Tests/CostAccountingTests.cs:31 | 17 | 3 | private static V3ResourceAddress ResourceZone => V3ResourceAddress.InZone(V3Zone.Resource); |
| BeforeDetachVersion | private | v3/tests/JarSystem.V3.Tests/EmptySlotTests.cs:13 | 2 | 1 | private const int BeforeDetachVersion = 0; |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:86 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = ["GateOpened"]; |
| ThrowOnGate | public | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:87 | 4 | 1 | public bool ThrowOnGate { get; set; } |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:101 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = ["ExecutionBound"]; |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:115 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = |
| ThrowOnDelivery | public | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:122 | 4 | 1 | public bool ThrowOnDelivery { get; set; } |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:136 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = ["WorkbenchOperationApplied"]; |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/ExecutionTests.cs:150 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = ["QueueResultConsumed"]; |
| Commits | public | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:226 | 15 | 2 | public List<CommitInfo> Commits { get; } = []; |
| WantsSnapshot | public | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:228 | 12 | 6 | public bool WantsSnapshot => false; |
| WantsSnapshot | public | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:235 | 12 | 6 | public bool WantsSnapshot => false; |
| World | public | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:243 | 375 | 67 | public World? World { get; set; } |
| Rejections | public | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:245 | 4 | 1 | public List<WorldCommandRejection> Rejections { get; } = []; |
| WantsSnapshot | public | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:247 | 12 | 6 | public bool WantsSnapshot => false; |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:269 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } |
| ThrowOnApply | public | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:271 | 20 | 3 | public bool ThrowOnApply { get; set; } |
| ValidationResult | public | v3/tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs:273 | 9 | 2 | public WorldCommandResult? ValidationResult { get; set; } |
| RoundEmpty | private | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:19 | 35 | 4 | private static readonly V3JarType RoundEmpty = new("圆", V3Liquid.Empty); |
| ResourceZone | private | v3/tests/JarSystem.V3.Tests/JarIdentityTests.cs:35 | 17 | 3 | private static V3ResourceAddress ResourceZone => V3ResourceAddress.InZone(V3Zone.Resource); |
| AllShapes | private | v3/tests/JarSystem.V3.Tests/ModelParityTests.cs:15 | 9 | 1 | private static readonly string[] AllShapes = { "圆", "方", "长", "三角" }; |
| RoundEmpty | private | v3/tests/JarSystem.V3.Tests/ObservationStreamTests.cs:16 | 35 | 4 | private static readonly V3JarType RoundEmpty = new("圆", V3Liquid.Empty); |
| ResourceZone | private | v3/tests/JarSystem.V3.Tests/ObservationStreamTests.cs:27 | 17 | 3 | private static V3ResourceAddress ResourceZone => V3ResourceAddress.InZone(V3Zone.Resource); |
| WarmupIterations | private | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:18 | 2 | 1 | private const int WarmupIterations = 2; |
| MeasurementIterations | private | v3/tests/JarSystem.V3.Tests/SolverPerformanceBaselineTests.cs:19 | 6 | 1 | private const int MeasurementIterations = 15; |
| RoundEmpty | private | v3/tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs:22 | 35 | 4 | private static V3JarType RoundEmpty => new("圆", V3Liquid.Empty); |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:21 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = ["QueueCancelled"]; |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:35 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = ["ExecutionBound"]; |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:49 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = ["QueueResultConsumed"]; |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/WebProjectionTests.cs:18 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = ["ExecutionBound"]; |
| WantsSnapshot | public | v3/tests/JarSystem.V3.Tests/WorldAuthorityTests.cs:493 | 12 | 6 | public bool WantsSnapshot => false; |
| _wantsSnapshot | private | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:12 | 3 | 1 | private readonly bool _wantsSnapshot; |
| Calls | public | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:23 | 15 | 1 | public int Calls { get; private set; } |
| LastCommit | public | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:25 | 60 | 15 | public CommitInfo? LastCommit { get; private set; } |
| LastSnapshot | public | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:27 | 9 | 1 | public WorldResourceSnapshot? LastSnapshot { get; private set; } |
| WantsSnapshot | public | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:29 | 12 | 6 | public bool WantsSnapshot => _wantsSnapshot; |
| Calls | public | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:42 | 15 | 1 | public int Calls { get; private set; } |
| WantsSnapshot | public | v3/tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs:44 | 12 | 6 | public bool WantsSnapshot => throw new InvalidOperationException("wants"); |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:13 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = ["ExecutionBound"]; |
| ThrowOnApply | public | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:14 | 20 | 3 | public bool ThrowOnApply { get; set; } |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:28 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = ["QueueCancelled"]; |
| ThrowOnApply | public | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:29 | 20 | 3 | public bool ThrowOnApply { get; set; } |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:43 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = ["QueueResultConsumed"]; |
| ThrowOnApply | public | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:44 | 20 | 3 | public bool ThrowOnApply { get; set; } |
| FactKinds | public | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:489 | 29 | 10 | public IReadOnlyCollection<string> FactKinds { get; } = ["WorkbenchOperationApplied"]; |
| ThrowOnApply | public | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:490 | 20 | 3 | public bool ThrowOnApply { get; set; } |
| AppliedFacts | public | v3/tests/JarSystem.V3.Tests/WorldSchedulerTests.cs:491 | 5 | 1 | public IReadOnlyList<ICommitFact> AppliedFacts { get; private set; } = Array.Empty<ICommitFact>(); |

## 需要人工/语义复核的典型项

- 公开成员即使无仓内调用，也可能是程序集对外 API；不能仅凭本索引删除。
- ASP.NET Minimal API request DTO 由参数绑定使用；JSON 序列化字段由反射/框架约定消费；HostSample / FPS 的公开入口可能由仓外宿主调用。
- Framework overrides（如 BackgroundService.ExecuteAsync）、扩展方法、方法组、LINQ delegate、反射、source generator 与动态路由不应按普通调用计数。
- 已确认保留：ModelPlanner.FindBestMatchingPathLegacy 被 SolverPerformanceBaselineTests.CompareLegacyAndQuantitySolverAcrossRepresentativeScenarios 调用，作为 Legacy/Quantity solver 对照基准。
- 局部候选仍需 GOV-030 / G3 复核：TransitionKind.ReservedLiquidTransfer（不能与仍在使用的 PrimitiveOpKind/ReservedLiquidTransferOp 混淆）；Execution.ReleaseLocked/MarkLockedZones 可空 Scope fallback；WorkbenchOperationQueue 的内部 PendingResultCountForExecution/CancelExecution 兼容成员。
- 另有若干 public Core/Model 成员仅有定义文本；它们可能是对外 API 或被动态消费者使用，保持候选状态，等待 G3 的四态判定。


## G3 候选判决增量（2026-12-10）

- 已清理：TransitionKind.ReservedLiquidTransfer（只有枚举定义，无引用）；Execution.ReleaseLocked / MarkLockedZones 的 nullable Scope fallback（全部调用点均传入非空 scope）。
- 保留：PrimitiveOpKind.ReservedLiquidTransfer / ReservedLiquidTransferOp（真实执行路径）；ModelPlanner.FindBestMatchingPathLegacy（SolverPerformanceBaselineTests 对照 oracle）；HostIdentityRegistry.ForgetJar、Execution.EvaluateCurrentStage、WorldScheduler.RemoveExecution（public 宿主/API 面）；WorkbenchOperationQueue.PendingResultCountForExecution / CancelExecution（测试直接验证）；SkillBlueprintCatalog.IsImplemented（经 SkillBlueprint.EffectImplemented 间接调用）。
- 本索引是词法候选表；动态/公开可达性结论以 54 号风险登记的 G3 判决表为准。

- IDE0051 实证补充：Zone.RemoveLiquidCore(int count) 仅定义、无调用，已删除；同名 RemoveLiquidCore(LiquidMark, int) 有生产调用，保留。
- GOV-034 最终门禁验证：IDE0051 规则未被屏蔽；Zone.RemoveLiquidCore(int) 与 ModelParityTests.Describe 两项仅定义、无调用的私有成员已删除；完整 CI run 48488696022 成功。
- G3 最终状态：GOV-030/031/032/033/034 全部 Verified；完整验收结论见 55/56 号文档。

## G4 新增内部符号索引增量（2026-12-10）

G4 最小内部拆分新增 8 个 C# 文件，仓库 C# 文件总数由 121 增至 129；测试 C# 文件仍为 56。

| 新文件 / 类型 | 可达入口 | 责任与边界 |
|---|---|---|
| V3SessionIdentityRegistry.cs / V3SessionIdentityRegistry | V3WorldSession._identities | Runtime-Core Workbench/Jar/Execution 双向身份映射；无 World 资源状态 |
| ExecutionEventStream.cs / ExecutionEventStream | Execution._eventStream | Execution 事件追加、载荷冻结、Observer 回调隔离与错误收集；不写 World |
| V3WorldEndpoints.cs / V3WorldEndpoints | Program.MapV3WorldEndpoints | meta/world/state/recreate/diagnostics/commits |
| V3SupplyEndpoints.cs / V3SupplyEndpoints | Program.MapV3SupplyEndpoints | supply/source-ledger/cycle 与 Producer 管理 |
| V3SimulationEndpoints.cs / V3SimulationEndpoints | Program.MapV3SimulationEndpoints | Runner 与 Simulation cycle |
| V3WorkbenchResourceEndpoints.cs / V3WorkbenchResourceEndpoints | Program.MapV3WorkbenchResourceEndpoints | Workbench/Jar/Liquid HTTP 命令 |
| V3ExecutionEndpoints.cs / V3ExecutionEndpoints | Program.MapV3ExecutionEndpoints | Preview/Start/Execution/Scheduler |
| V3EndpointResults.cs / V3EndpointResults | Endpoint modules | 结构化 V3CommandResult 到 HTTP 状态映射 |

- 所有 Endpoint module 均为 internal；路由总数仍为 38 个 method+route。
- 新增内部类型没有公开 API / Contracts 影响；动态入口是 Program 的显式 module 调用，不依赖反射或程序集扫描。
- 词法索引本体不伪装为 Roslyn 语义图；以上新增类型已逐项给出静态入口和所有者。
