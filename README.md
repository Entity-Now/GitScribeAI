# GitScribeAI

基于 **.NET 10 + Avalonia UI** 的跨平台桌面工具：读取本地 Git Commit / Diff，通过 **双层 AI 调度** 自动生成专业 Release Version 描述（Release Notes）。

![example](./docs/images/GitScribeAI.png)

## 架构

```
表现层 (Avalonia Views / MVVM)
        │
业务控制层 (ViewModels)
        │
核心领域层 (GitScribeAI.Core)
        │
基础设施层 (Git CLI / OpenAI HttpClient / 加密配置)
```

| 项目 | 职责 |
|------|------|
| `GitScribeAI.Core` | 领域模型、接口、Prompt 模板 |
| `GitScribeAI.Infrastructure` | Git CLI、OpenAI 兼容客户端、双层编排、加密设置 |
| `GitScribeAI.Desktop` | Avalonia 桌面 UI、DI 引导 |

### 双层 AI 流程

1. **Map**：对每条 commit 的 message + diff 并行调用大模型，提炼 `[Category] 一句话摘要`（`SemaphoreSlim` 控频）。
2. **Reduce**：将全部摘要注入全局 Prompt，去重分类，生成 Markdown Release Notes。

## 环境要求

- .NET 10 SDK
- 本机已安装 `git` 并在 PATH 中
- 任意 OpenAI 兼容 API（OpenAI / DeepSeek / Azure OpenAI / Ollama 等）

## 构建与运行

```bash
cd AutoMadeVersionDescribe
dotnet restore
dotnet build
dotnet run --project src/GitScribeAI.Desktop
```

## 使用说明

1. **浏览**选择本地 Git 仓库，点 **刷新** 加载 Commit 列表与历史 Tag。
2. **当前要生成的版本**：可「自定义版本号」，或从 **git tags** 列表选择历史版本。
3. **Since / Until**：从下拉列表可视化选择（显示短哈希、提交说明、时间、作者）。
4. 右上角 **用户设置**：配置 AI 接入与可编辑 Prompt 模板；配置写入 `appsettings.json`。
5. 点击 **生成 Release Notes**，完成后复制 Markdown 结果。

配置文件位置（`appsettings.json`）：

- macOS: `~/Library/Application Support/GitScribeAI/appsettings.json`
- Linux: `~/.config/GitScribeAI/appsettings.json`（随 XDG）
- Windows: `%APPDATA%\GitScribeAI\appsettings.json`

JSON 结构概要：

```json
{
  "ai": { "apiBaseUrl": "...", "encryptedApiKey": "...", "model": "...", ... },
  "git": { "defaultMaxCommits": 50, "lastRepositoryPath": "..." },
  "prompts": {
    "stage1System": "...",
    "stage1UserTemplate": "...含 {hash} {diff} 等...",
    "stage2System": "...含 {version}...",
    "stage2UserTemplate": "...含 {summaries}..."
  }
}
```

## 设计要点

- **非阻塞 UI**：Git 与网络全部 `async/await`，可取消。
- **凭证隔离**：API Key 禁止明文落盘。
- **进程安全**：Git 调用使用 `ProcessStartInfo.ArgumentList`，禁止 shell 拼接。
- **Token 防护**：超长 Diff 变更行采样 + 字符硬截断。
- **弹性网关**：`IChatCompletionService` 抽象，换厂商无需改 UI。

## 许可证

内部工具 / 按需调整。
