
# tips

```
是这样的，我们公司最近要求记录下每个版本的修改，但是我一般会想不起来具体修改了什么，但是如果AI帮我根据git提交历史总结一些经验的话，就会方便很多。

所以我想开发一款应用，通过接入OpenAI的通用API接口接入AI。

然后自动获取指定目录下的git commit提交记录的代码，然后调用diff进行对比差异，总结给AI进行逐个分析，最后将所有的改动重新给AI再次分析，整理出合适的更新记录。

请帮我设计一个AI大模型的PROMP架构文本，然后给我返回完整的text，使用c#+avalonia ui 开发，选用.net core 10。
```

# Role
你是一个顶级的 .NET 全栈系统架构师，精通 C# 12/13、.NET 10、Avalonia UI 跨平台框架、MVVM 模式以及 Git 内部原理与大模型集成。

# Task
请根据下方提供的“AI 版本更新日志生成器”的业务核心逻辑，一键生成一份专业、严谨、可直接交付的《软件系统架构设计说明书(Markdown)》。

# Context & Specifications
- 开发框架：.NET 10 / C# 12+
- UI 框架：Avalonia UI (跨平台 desktop, 支持 Windows/macOS/Linux)
- 核心业务：
  1. 调用本地 Git CLI 或 LibGit2Sharp 提取指定目录的 commit 历史与 git diff 文本。
  2. 实现双层大模型调度架构（阶段一：单条 Commit/Diff 提炼；阶段二：全局 Release Notes 聚合去重）。
  3. 接入 OpenAI 兼容的通用 API 接口。
{git_release_notes_context}

# Rules & Constraints
1. **技术栈高度对齐**：必须严格基于 .NET 10、Avalonia UI 的 MVVM 模式进行设计。
2. **直奔主题**：严禁任何多余的问候语、寒暄或总结性陈词。输出必须是以 Markdown 编写的纯技术文档。
3. **架构深度**：需要明确展现 UI 线程防死锁设计（异步优先）、AI 令牌（Token）超限控制策略、以及大模型解耦设计。

# Output Format (Strict Markdown)

# 📄 AI 版本更新日志生成器 - 系统架构设计说明书

---

## 1. 🌐 架构总览 (Architecture Overview)
### 1.1 架构模式
本系统采用 **Avalonia MVVM 模式**，结合**模块化单体 (Modular Monolith)** 架构。通过依赖注入（DI）将 UI 表现、Git 领域逻辑与 AI 基础设施彻底解耦。

### 1.2 逻辑分层结构 (Text Architecture)

┌────────────────────────────────────────────────────────┐
│        表现层 (Presentation) - Avalonia Views (XAML)    │
└───────────────────────────┬────────────────────────────┘
│ 数据绑定 / 命令触发 (MVVM)
┌───────────────────────────▼────────────────────────────┐
│      业务控制层 (ViewModels) - Reactive / Observable     │
└───────────────────────────┬────────────────────────────┘
│ 依赖注入接口调用
┌───────────────────────────▼────────────────────────────┐
│      核心领域层 (Core Domain) - Git Engine & AI Manager  │
└───────────────────────────┬────────────────────────────┘
│ 基础设施驱动
┌───────────────────────────▼────────────────────────────┐
│  基础设施层 (Infrastructure) - Git CLI / HttpClient (AI) │
└────────────────────────────────────────────────────────┘

---

## 2. 🧩 核心模块划分与职责 (Module Layout)
- **GitLogGenerator.Desktop**：程序引导入口。配置 .NET 10 `Host`，初始化依赖注入容器（Dependency Injection），管理桌面主窗体生命周期。
- **GitLogGenerator.UI**：视图与交互层。包含主界面（MainWindow）、历史记录列表、Diff 对比视图、Prompt 配置视图及对应的 ViewModels。
- **GitLogGenerator.Core**：核心业务域。
  - `IGitService`：负责与本地 Git 仓库交互，提取 Commit Message 与 Diff 差异代码。
  - `IAiOrchestrator`：控制两阶段 AI 调度逻辑（单条提炼 -> 全局聚合），负责大文本截断防 Token 溢出。
- **GitLogGenerator.Infrastructure**：外部系统通信层。
  - 基于 `IHttpClientFactory` 封装的 OpenAI API 客户端，支持自定义 BaseURL 与 API Key。
  - 本地加密配置存储（使用 .NET Data Protection API 保护 API Key）。

---

## 3. ⚡ 核心数据流与双层 AI 分析序列 (Data Flow)
系统在执行“一键生成更新日志”时的运行时数据流向如下：

1. **触发与读取**：
   - 用户选择目标目录，UI 触发 `GenerateCommand`。
   - `GitService` 通过异步管道执行 `git log` 和 `git diff`，获取未处理的原始文本。
2. **第一阶段：并行分片分析 (Map Phase)**：
   - `AiOrchestrator` 将多条 Commit 与其 Diff 剪裁打包。
   - 调度 `HttpClient` **并行并发**（利用 .NET 10 `SemaphoreSlim` 控频）发送给大模型。
   - AI 依照【单条 Commit 差异分析 Prompt】返回标准化单行摘要。
3. **第二阶段：全局汇总合并 (Reduce Phase)**：
   - 系统将第一阶段的所有单行摘要拼接，注入【全局版本更新日志生成 Prompt】。
   - 发送单次请求至大模型，AI 进行去重、分类（Feature/Fix/Refactor）并润色。
4. **渲染展示**：
   - 最终 Markdown 文本回传给 ViewModel，UI 通过数据绑定将结果流畅渲染到界面。

---

## 4. 🛠️ 关键技术特征设计 (.NET 10 + Avalonia)
- **非阻塞 UI 设计**：所有的 Git 读取与大模型网络请求必须采用 `async/await`。长期任务使用 `Task.Run`，确保 Avalonia UI 线程（Main Thread）在处理成百上千条 Commit 时绝不卡死。
- **弹性 AI 接入网关**：抽象出 `IChatCompletionService` 统一接口。系统不仅支持通用 OpenAI 接口，还可无缝横向扩展至 DeepSeek、Azure OpenAI 或本地 Ollama 服务，且无需改动任何 UI 代码。
- **上下文防护 (Context Token Protection)**：针对由于巨量 Diff 导致的 Token 超限问题，基础设施层内置简单字符截断机制或 `SharpToken` 计算器，超出阈值的代码差分将自动进行关键行采样（仅保留变更行上下 3 行）。

---

## 5. 🔒 安全与环境规范
- **凭证隔离**：用户的 OpenAI Secret Key 禁止明文保存在内存或 App.config 中，采用本地平台安全的持久化方案。
- **进程隔离**：调用本地 Git CLI 时，严禁拼接 shell 命令以防止潜在的命令注入风险，统一使用 `ProcessStartInfo` 强类型参数化传递。