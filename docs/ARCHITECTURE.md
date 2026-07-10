# GitScribeAI — 系统架构设计说明书（落地版）

> 对应需求文档：`GitScribeAI.md`  
> 技术栈：**.NET 10 / C# 13 / Avalonia UI 12 / MVVM / Modular Monolith**

---

## 1. 架构总览

### 1.1 架构模式

采用 **Avalonia MVVM** + **模块化单体（Modular Monolith）**。  
通过 `Microsoft.Extensions.DependencyInjection` 将 UI、领域接口与基础设施实现彻底解耦。

### 1.2 逻辑分层

```
┌────────────────────────────────────────────────────────┐
│   表现层 Presentation — Avalonia Views (XAML)          │
│   GitScribeAI.Desktop/Views                            │
└───────────────────────────┬────────────────────────────┘
                            │ DataBinding / ICommand
┌───────────────────────────▼────────────────────────────┐
│   业务控制层 ViewModels — CommunityToolkit.Mvvm        │
│   MainViewModel / CommitSummaryItemViewModel           │
└───────────────────────────┬────────────────────────────┘
                            │ DI 接口调用
┌───────────────────────────▼────────────────────────────┐
│   核心领域层 Core Domain                               │
│   IGitService / IAiOrchestrator / IChatCompletionService│
│   Models · PromptTemplates                             │
└───────────────────────────┬────────────────────────────┘
                            │ 基础设施驱动
┌───────────────────────────▼────────────────────────────┐
│   Infrastructure                                       │
│   GitCliService · OpenAiChatCompletionService          │
│   AiOrchestrator · DiffTruncator · JsonSettingsService │
└────────────────────────────────────────────────────────┘
```

### 1.3 解决方案结构

| 项目 | 职责 |
|------|------|
| `GitScribeAI.Core` | 领域模型、抽象接口、双层 Prompt 模板（零外部依赖） |
| `GitScribeAI.Infrastructure` | Git CLI、HTTP AI 客户端、编排器、加密配置、DI 扩展 |
| `GitScribeAI.Desktop` | 程序入口、Avalonia UI、ViewModel、文件夹选择服务 |

---

## 2. 核心模块与接口

### 2.1 `IGitService`

- `IsGitRepositoryAsync`：校验路径
- `GetCommitsAsync`：按 Since/Until/MaxCommits 拉取历史，并为每条 commit 附加 `git show` diff

实现：`GitCliService`  
- 使用 `ProcessStartInfo.ArgumentList` **强类型参数**，禁止 shell 拼接（防命令注入）  
- 自定义 log pretty 分隔符 `\x1f` / `\x1e` 解析字段

### 2.2 `IChatCompletionService`

OpenAI 兼容 Chat Completions 抽象，实现：`OpenAiChatCompletionService`  
- 自定义 BaseURL + Bearer API Key  
- 可对接 OpenAI / DeepSeek / Azure OpenAI / Ollama（兼容路径 `/v1/chat/completions`）

### 2.3 `IAiOrchestrator`（双层调度）

实现：`AiOrchestrator`

| 阶段 | 名称 | 行为 |
|------|------|------|
| 0 | Git | 读取 commit + diff |
| 1 | Map | `SemaphoreSlim` 限流并行，单条 Prompt 提炼 `[Category] 摘要` |
| 2 | Reduce | 拼接摘要，全局 Prompt 生成 Markdown Release Notes |
| 降级 | Fallback | 阶段二失败时本地按分类拼装 Markdown |

### 2.4 `IDiffTruncator`（Token 防护）

1. 变更行采样：保留 `+/-` 行及上下 3 行上下文  
2. 字符硬截断：头 70% + 尾部，插入截断标记  

### 2.5 `ISettingsService`

- 路径：`%APPDATA%/GitScribeAI/settings.json`（macOS 为 ApplicationData）  
- API Key：**AES-GCM** + 机器/用户派生密钥，禁止明文落盘  

---

## 3. 运行时数据流

```
用户点击「生成」
    → MainViewModel.GenerateCommand
    → 保存设置（刷新 Key/URL）
    → IAiOrchestrator.GenerateReleaseNotesAsync
        → IGitService.GetCommitsAsync          // 进度 Phase=Git
        → 并行 IChatCompletionService × N     // Phase=AI-Map
        → 单次 IChatCompletionService         // Phase=AI-Reduce
    → 绑定 ReleaseNotesMarkdown + CommitItems
```

进度通过 `IProgress<GenerationProgress>` 回传 UI，全部路径 `async/await`，支持 `CancellationToken` 取消。

---

## 4. 关键技术特征

| 关注点 | 实现 |
|--------|------|
| UI 线程不阻塞 | 长任务全异步；Avalonia 绑定属性在 UI 上下文更新 |
| 令牌超限 | Diff 采样 + MaxDiffChars 截断 |
| 并发控频 | `SemaphoreSlim(MaxConcurrency)`，默认 3，上限 8 |
| 大模型解耦 | UI 只依赖 `IAiOrchestrator` / 设置；换模型不改 XAML |
| 安全 | Key 加密存储；Git 无 shell；无硬编码密钥 |

---

## 5. Prompt 架构（摘要）

- **Stage1 System**：单行中文摘要，强制 `[Feature|Fix|Refactor|Docs|Perf|Chore|Other]`  
- **Stage1 User**：Hash / Author / Subject / Body / Diff  
- **Stage2 System**：固定 Markdown 章节（Features / Fixes / Refactor / Other），去重润色  
- **Stage2 User**：版本号 + 逐条摘要列表  

完整模板见：`GitScribeAI.Core/Prompts/PromptTemplates.cs`

---

## 6. 扩展点

1. 新增 AI 厂商：实现 `IChatCompletionService`，在 `DependencyInjection` 替换注册  
2. 改用 LibGit2Sharp：实现 `IGitService`，无需动 UI  
3. 导出文件：在 `MainViewModel` 增加 SaveFile 命令即可  
4. 多语言 Prompt：将模板外置为资源文件  

---

## 7. 构建

```bash
dotnet build GitScribeAI.slnx
dotnet run --project src/GitScribeAI.Desktop
```
