# ZD 项目协作规则

ZD 是一款支持多人合作的 2D 丧尸防御 RTS，使用 Godot 4.8 .NET 和 C#（`net10.0`）开发。开发时重点关注**大规模尸潮的模拟与绘制性能**、**玩家建造与改图对动态寻路的影响**，以及**固定逻辑步下的回放与联机状态一致性**。

## 项目上下文索引

接手任务或向子代理派单前，优先阅读对应文档获取上下文，避免盲目全仓搜索：

- [DEVELOPMENT_PLAN.md](DEVELOPMENT_PLAN.md)：当前里程碑进度、待办项、试玩操作、复测脚本与各阶段实测记录，同时作为**跨 Agent / 跨会话的核心交接（Handoff）文档**。
- [docs/TECHNICAL_DESIGN.md](docs/TECHNICAL_DESIGN.md)：核心架构约定（20 TPS 固定逻辑步、模拟/输入/表现/联机边界、步内执行顺序、兵种与战斗结算、动态寻路与流场、建造让位、局域网快照与确定性指令回放）。
- [docs/M6_PERFORMANCE.md](docs/M6_PERFORMANCE.md) 与 `docs/benchmarks/`：大规模性能瓶颈分析、采样口径与终态哈希基线。
- [docs/M7_LAN.md](docs/M7_LAN.md)：双人局域网协议、专项反例与双进程压力验收说明。
- 代码与测试目录边界：
  - `src/Simulation/`：纯 C# 权威模拟层（地图、实体与兵种定义、寻路与流场、空间网格、建造、战斗、五波防守、世界快照），可脱离游戏窗口测试，不依赖节点生命周期、镜头、音效或墙钟时间。
  - `src/Network/`：局域网 TCP 会话、二进制编解码与地图/世界快照同步。
  - `src/Input/`、`src/Presentation/`、`scenes/game/Main.cs`：本地输入与数字编队、等距/正俯视投影、地形/单位/密集尸群绘制、HUD 与主场景组装。
  - `tests/`：无窗口测试场景（`*Tests.tscn`）及自动化回归脚本（`smoke.sh`、`loopback.sh`、`replay.sh`、`lan-match.sh`、`performance.sh`）。

## 跨 Agent 串行切换与交接（Handoff）

- **单主代理串行工作**：不同 Agent 工具（如 Antigravity 与 Codex）的工作模式可能不同，用户侧会保证**同一时间不会让两个 Agent 同时工作**。当前活跃的主代理无需顾虑外部 Agent 并发改文件，只需按自身模式协调本会话内的子代理即可。
- **接手前先核对 Git 改动**：若对话开始前（或对话间隔期间）有其他 Agent 留下的修改，用户会提醒当前模型。收到提醒（或发现工作区状态与既有上下文不一致）时，主代理必须**先查看 Git 中的改动**（执行 `git status`、`git log` 最近提交、`git diff` / `git show`），结合 [DEVELOPMENT_PLAN.md](DEVELOPMENT_PLAN.md) 与 [docs/TECHNICAL_DESIGN.md](docs/TECHNICAL_DESIGN.md) 摸清前序改动的范围、接口变化与未提交内容后，再制定计划、修改代码或向子代理派单，严禁盲目覆盖或回退已有进展。
- **维护 `DEVELOPMENT_PLAN.md` 交接闭环**：
  - **接手定位**：优先读取 [DEVELOPMENT_PLAN.md](DEVELOPMENT_PLAN.md) 顶部的当前进度与下一步、活跃里程碑的任务勾选状态，以及底部的验收记录，快速承接上下文。
  - **收尾留档**：完成可独立交付的阶段任务或里程碑后，及时在 [DEVELOPMENT_PLAN.md](DEVELOPMENT_PLAN.md) 中同步已验证的勾选项、顶部当前状态/下一步、复测命令、实测数据与遗留问题（架构边界变化时同步 [docs/TECHNICAL_DESIGN.md](docs/TECHNICAL_DESIGN.md)），保证后续任意 Agent 接手时都能无缝衔接。

## 角色分工

同时支持 **Antigravity（`agy` / App / IDE）** 与 **Codex** 的多代理协作模式：

| 角色 | 子代理标识（`TypeName`） | Antigravity 配置建议 | Codex 对应配置 | 职责与主要文件范围 |
| --- | --- | --- | --- | --- |
| Orchestrator（主代理） | 主会话 | `Gemini Neon (High)`、`Gemini Carbon (High)` 或 `Orchestrator` 模式 | `GPT-6.3 Astra, high` | 澄清需求，设计架构与公共接口，拆分任务，管理共享文件，集成验证并最终验收 |
| Core Developer（核心开发） | `core_developer` | `Model` 默认 `inherit`（或 `pro`）；开启读写与命令权限，禁止转派 | `GPT-6.2 Sol, high`（`.codex/agents/core_developer.toml`） | 实现 `src/Simulation/`、`src/Network/` 中的寻路、空间索引、战斗模拟、确定性回放与联机同步等复杂逻辑 |
| Executor（功能开发） | `executor` | `Model` 默认 `inherit`（用户指定或高频并行时可选 `Gemini Helium (High)` / `flash`）；开启读写与命令权限，禁止转派 | `GPT-6 Luna, high`（`.codex/agents/executor.toml`） | 按约定接口实现 `src/Presentation/`、`src/Input/`、场景、建筑、资源、UI 与常规玩法逻辑 |
| Tester（测试） | `tester` | `Model` 默认 `inherit`（或 `Gemini Helium (High)` / `flash`）；开启读写与命令权限，禁止转派 | `GPT-6 Luna, high`（`.codex/agents/tester.toml`） | 在 `tests/` 下编写和运行单元/场景测试、指令回放、联机回归与性能基准，复现问题并记录实测数据，不改动被测实现 |
| Reviewer（独立审查） | `reviewer` | `Model` 默认 `inherit`（或 `pro`）；**只读权限**（关闭写入），禁止转派 | `Antigravity CLI (agy)` 只读外部审查 | 在独立上下文中审查变更差异，指出正确性、性能、确定性/联机一致性风险与测试缺口 |

## 何时与如何委派

- **主代理直接处理**：需求讨论、架构问答、代码查询和单模块简单修改由主代理直接完成。用户要求只讨论或指定单代理执行时，遵从用户要求，不改文件（仅讨论时）、不启动子代理。
- **并行子代理委派**：对包含多个可按文件边界独立交付的开发或验证任务，主代理应主动并行启动对应角色的子代理（按需选用角色，无需凑齐全部角色；子代理不再向下转派）：
  - **在 Antigravity（`agy` / App / IDE）中**：
    1. **角色定义与启动**：在同一轮并行调用 `invoke_subagent` 启动互不依赖的子任务（无需轮询，子代理完成或阻塞时系统自动唤醒主代理）。若工作区未预置 `.agents/agents/<name>.md`，主代理可在会话首次委派前用 `define_subagent` 按上表注册所需角色（`core_developer` / `executor` / `tester` 设 `EnableWriteTools: true, EnableMCPTools: true, EnableSubagentTools: false`；`reviewer` 设 `EnableWriteTools: false, EnableMCPTools: true, EnableSubagentTools: false`），也可直接调用内置 `TypeName: "self"`（读写任务）或 `TypeName: "research"`（纯静态只读检索，无命令与网络权限）并在 `Role` 中标明角色名。
    2. **模型与容错**：`invoke_subagent` 的 `Model` 默认使用 `inherit`（继承当前会话可用模型），仅在用户明确要求拆分模型时指定其他模型档位。若遇到配额耗尽或模型不可用，先向用户说明或由主代理接手，不静默降级模型。
    3. **自包含任务说明**：Antigravity 子代理启动时拥有全新独立上下文，看不到主会话历史。`Prompt` 必须完整包含：① 任务目标及关联的 `docs/TECHNICAL_DESIGN.md` 约束；② 约定的共享数据结构与方法签名；③ 允许读取参考的文件和**唯一允许修改**的文件列表；④ 是否在子代理内执行编译/测试及交付报告格式。
    4. **工作区与并发构建安全**：默认使用 `Workspace: "inherit"`，同一文件同一时间只允许一个代理修改。**多个 `inherit` 子代理并行修改不同 `.cs` 文件时，不要在子代理内同时运行 `dotnet build ZD.csproj` 或并行启动 Godot 进程**（避免 `bin/obj` 文件锁与 `.godot` 缓存冲突）；由主代理整合后统一编译验证，或在代码落盘后单独委派 `tester` 串行执行测试套件。若两个子任务确需隔离修改重叠文件并各自独立编译，使用 `Workspace: "branch"`（独立 Git worktree），完成后由主代理审查合并。
    5. **复用空闲子代理**：完成任务的子代理保持 `idle` 状态并保留上下文；同一模块后续补充修改或修复审查意见时，优先通过 `send_message`（传入其 `conversationId`）继续指派，无需重复新建。
  - **在 Codex 中**：沿用 `.codex/config.toml` 与 `.codex/agents/*.toml` 创建对应角色子代理并显式指定表中模型和推理等级；模型不可用或并发名额不足时由主代理接手或分批执行，并说明实际分工。

## 开发与验收

1. **前置确认**：主代理先说明假设、计划和可验证的完成条件。影响玩法、公共接口或联机/回放行为的歧义先向用户确认。
2. **锁定接口与共享文件**：主代理先约定共享数据结构、接口和测试条件。共享文件（如 `project.godot`、`ZD.csproj`、`scenes/game/Main.cs`、网络与快照公共协议、`DEVELOPMENT_PLAN.md`、`docs/TECHNICAL_DESIGN.md`）由主代理统一协调修改。
3. **子代理交付规范**：子代理只修改任务所需文件，沿用现有风格，保留他人改动。发现需要调整公共接口或越出分工范围时，先暂停并反馈主代理。交付时列出改动文件、执行的检查、结果和未解决的问题。
4. **整合与分级验证**：主代理检查实际 `git diff` 差异，整合实现与测试。修复缺陷时先复现再验证修复。根据变更影响面执行对应验证，不把未运行的检查标为通过：
   - 编译与启动冒烟：`dotnet build ZD.csproj`（保持 0 警告、0 错误）与 `bash tests/smoke.sh`
   - 模块无窗口测试：`GODOT_MCP_RUNTIME=0 godot --headless --path . res://tests/<Name>Tests.tscn`（按需覆盖 `Map`、`Unit`、`Navigation`、`Crowd`、`Building`、`Command`、`Combat`、`Roster`、`Defense`、`Lan`）
   - 确定性回放与联机回归（涉及模拟步顺序、实体状态、指令校验或网络快照时必跑）：`bash tests/replay.sh`、`bash tests/lan-match.sh`
   - 大规模性能与终态基线（涉及寻路、空间索引、索敌战斗热路径或密集绘制时必跑）：`bash tests/performance.sh`（纯模拟校验可用 `--headless`）
5. **实测数据记录**：涉及大规模模拟时记录单位数量、测试场景、硬件和耗时（如模拟步 P95/最大值、帧间隔、托管分配与 GC），区分性能目标与实测结果。涉及联机时验证房主与客户端的关键权威状态（如抢建扣费、伤害精度、死亡清理、地形版本校正与波次胜负）。
6. **闭环汇总与交接**：主代理评估审查意见，修复确认的问题并复测；按上文 Handoff 规则同步更新 [DEVELOPMENT_PLAN.md](DEVELOPMENT_PLAN.md)（及涉及架构变更时的 [docs/TECHNICAL_DESIGN.md](docs/TECHNICAL_DESIGN.md)）。向用户汇总交付内容、验证结果、未验证项和剩余风险。

## 独立审查（Reviewer）

- **触发条件**：优先对核心模拟算法（寻路、流场、空间索引、战斗结算）、确定性回放、网络快照协议和跨模块集成变更安排独立审查。
- **执行方式**：
  - **在 Antigravity 内**：主代理调用只读 `reviewer` 子代理（通过 `define_subagent` 设置 `EnableWriteTools: false`）在独立上下文中执行审查，提供最小必要的 `git diff`、接口定义与验收条件，不允许审查子代理修改文件或提交代码。
  - **在 Codex 等外部代理内**：用户已明确授权向 Antigravity 提供相应项目内容时，在授权范围内调用 `agy` 执行只读审查（本文件本身不授予对外发送权限，排除密钥、凭据及无关数据）；缺少授权、工具不可用或无法保证只读时，由主代理本地审查并说明未进行外部审查。
- **审查重点与格式**：重点核查 `src/Simulation/` 是否严格与表现层/帧率/音效解耦，20 TPS 步内顺序、实体 ID、集合遍历顺序、百分之一生命精度及地图 `Version` / `TerrainVersion` 失效边界是否影响回放或联机一致性，高密度热路径是否引入额外候选扫描或托管内存分配，以及关键反例测试是否完备。按严重程度列出问题，附文件与行号位置、触发条件、影响和验证建议，由主代理独立核实后决定如何处理。

## 项目约定

- **CodeGraph 与检索**：若当前会话已启用 CodeGraph MCP（`codegraph_*` 工具，用法见 `.cursor/rules/codegraph.mdc`）且 `.codegraph/` 索引可用，结构性查询由主代理优先使用 CodeGraph 直接完成，不委派子代理重复探索；未挂载 CodeGraph MCP 时按上文目录索引定向读取。
- **Godot 运行与 MCP 避让**：命令行运行无窗口测试或基准统一设置 `GODOT_MCP_RUNTIME=0`，避免抢占编辑器 MCP 端口；工程已完成首次导入后，不要在 Godot 编辑器已打开时重复执行 `godot --headless --path . --import`。
- **最小改动**：保持改动最小，只处理当前需求。未经用户要求，不做无关重构，不引入完整 ECS、通用事件总线或额外调度服务。
