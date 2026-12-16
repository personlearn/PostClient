# PostClient · 接口管理平台

面向个人与小团队内网使用的接口文档管理工具：按项目管理接口，粘贴 cURL 自动生成结构化接口文档（字段表 + JSON 示例 + cURL 示例），支持导出 Markdown / zip / JSONL，支持在线发包调试，并通过 **MCP** 把接口能力暴露给 AI 助手（HTTP 与 stdio 两种传输）。

- 前端：Vue 3 + Vite + TypeScript + Element Plus + Pinia + markdown-it
- 后端：.NET 11（ASP.NET Core Minimal API）+ SQLite（Microsoft.Data.Sqlite，WAL）+ ModelContextProtocol SDK
- 部署形态：本机单进程，前端构建产物由后端从 `wwwroot` 直接托管

---

## 快速开始

前置：.NET SDK 11、Node.js 20+。

### 1. 构建前端（首次或前端改动后）

```powershell
cd web
npm install
npm run build      # 输出到 src/PostClient.Api/wwwroot
```

`vue-router` 固定为 `4.5.1`，请保留精确版本并提交 `web/package-lock.json`。4.6.x 在页面隐藏时调用 `history.replaceState` 保存滚动位置，在受影响的 Edge 版本中会使最小化的窗口重新弹出；升级前需验证最小化、切换窗口和前进/后退行为。

### 2. 启动后端

```powershell
cd ..
dotnet run --project src/PostClient.Api
```

打开 <http://localhost:5080>。首次启动会在程序目录下的 `data/postclient.db` 自动建库。

### 前端开发模式（可选）

后端跑在 5080 时，另开终端：

```powershell
cd web
npm run dev        # http://localhost:5173，/api 与 /mcp 代理到 5080
```

### IIS 部署

网站物理路径应指向 .NET 发布目录。项目的 `src/PostClient.Api/web.config` 会随发布保留，移除本站点的 `WebDAVModule` 和 `WebDAV` 处理程序，防止 IIS 提前拦截 API 的 `PUT` / `DELETE` 请求并返回 405。

如果 IIS 报 `500.19 / 0x80070021`，提示 `modules` 配置节被锁定，请在管理员 PowerShell 中仅为该站点解锁（将 `postclient` 替换为实际站点名称）：

```powershell
& "$env:windir\System32\inetsrv\appcmd.exe" unlock config postclient /section:system.webServer/modules
```

---

## 配置

`src/PostClient.Api/appsettings.json` 或环境变量：

| 配置项 | 环境变量 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `Urls` | `ASPNETCORE_URLS` | `http://localhost:5080` | 监听地址；内网共享可改为 `http://0.0.0.0:5080` |
| `Data:DbPath` | `POSTCLIENT_DB` | 程序目录 `data/postclient.db` | SQLite 文件绝对路径 |
| — | `POSTCLIENT_DATA_DIR` | — | 数据目录（未设 `DbPath`/`POSTCLIENT_DB` 时生效） |
| `Auth:ApiKey` | `POSTCLIENT_APIKEY` | 空（不鉴权） | 设置后 `/api` 与 `/mcp` 需要 `X-Api-Key: <key>` 或 `Authorization: Bearer <key>` |

> 前端若开启了 API Key：点右上角 **API Key** 按钮填入，浏览器会保存在 localStorage 并随请求附带。

---

## 功能说明

### 项目与接口

- 每个项目有名称、唯一标识 `key`（`^[a-z0-9][a-z0-9_-]{0,31}$`）、可选 Base URL、描述。
- 接口包含：方法、路径（`{id}` 自动识别为 Path 参数）、分组、状态、摘要、Markdown 描述、认证（none / bearer / basic）、请求头、Path/Query 参数、请求体（none / json / urlencoded / multipart / raw）、响应列表。
- JSON 请求体/响应支持两种编辑方式：直接改字段表，或填写示例 JSON 后「从示例生成字段」自动推断类型与层级（重新生成时保留已有字段说明与必填标记）。
- 每次保存生成一个版本快照，可查看与恢复历史版本；保存使用乐观锁，遇到他人修改返回 409 并提示加载最新版本。

### 从 cURL 导入

项目页点「从 cURL 导入」，粘贴浏览器 Copy as cURL（bash / cmd）或 PowerShell 续行格式的命令，解析为方法、路径、Query、请求头、认证与请求体（JSON 自动推断字段表），确认名称/分组后保存。无法识别的参数会以 warning 提示，不会被静默丢弃。

### Markdown 文档与导出

- 单接口文档、项目文档均可实时预览，可勾选「脱敏敏感请求头」（`Authorization` / `Cookie` 等）。
- 下载格式：
  - `.md`：`{projectKey}-api.md` 单文件文档（目录 + 分组 + 接口详情 + cURL 示例）
  - `.zip`：`{projectKey}-docs.zip` 文档包（`index.md` + 分组目录 + 每个接口一个 `METHOD-NAME.md`）
  - `.jsonl`：`{projectKey}-endpoints.jsonl` 每行一个 `{"projectKey":..,"endpoint":{..}}`
- 支持 JSONL 导入（`merge` 按「方法 + 路径」新增或更新；`replace` 先清空当前项目），整批在单个事务内完成，任意行失败全部回滚。

### 在线调试

接口编辑页「在线调试」标签页：按接口定义自动带出 Path / Query / Header / 请求体 / 认证，手动改 Base URL 后点击「发送请求」。后端代理发送，限制 `http`/`https`、默认超时 30s（1–120s 可调）、响应体超过 2MB 截断并标记。不支持页面内发送 multipart 文件表单（可复制 cURL 在终端执行）。

---

## MCP 接入

已暴露 9 个工具：`list_projects`、`list_endpoints`、`search_endpoints`、`get_endpoint`、`get_project_doc`、`parse_curl`、`create_endpoint`（支持 `curl` 文本、结构化 `endpoint` 或两者叠加）、`update_endpoint`（必须带 `version`，冲突返回当前版本）、`delete_endpoint`（必须 `confirm=true`）。

### 方式一：HTTP（流式）

- 服务已在运行时直接连：`http://localhost:5080/mcp`
- 通用 MCP 客户端配置示例：

```json
{
  "mcpServers": {
    "postclient": {
      "type": "http",
      "url": "http://localhost:5080/mcp",
      "headers": { "X-Api-Key": "（若开启鉴权则填写）" }
    }
  }
}
```

### 方式二：stdio（本地子进程）

配置 JSON（路径按实际发布/构建目录调整）：

```json
{
  "mcpServers": {
    "postclient": {
      "command": "dotnet",
      "args": ["C:\\path\\to\\PostClient\\src\\PostClient.Api\\bin\\Debug\\net11.0\\PostClient.Api.dll", "--mcp-stdio"],
      "env": { "POSTCLIENT_DB": "C:\\path\\to\\postclient.db" }
    }
  }
}
```

stdio 模式日志写到 stderr（Warning 及以上），stdout 只用于 MCP 协议帧。建议先用 `dotnet publish src/PostClient.Api -c Release -o publish` 再指向 `publish\PostClient.Api.dll`。

`create_endpoint` 的 `curl` 用法示例：传入一段 `curl 'https://api.example.com/api/v1/items' -H 'Content-Type: application/json' -d '{"sku":"A1","qty":2}'`，即可解析并保存为接口（方法、路径、字段表、示例一并生成）。

---

## REST API 摘要

| 方法与路径 | 说明 |
| --- | --- |
| `GET /api/projects` | 项目列表（含接口数量） |
| `POST /api/projects` · `GET/PUT/DELETE /api/projects/{id}` | 项目增删改查（重名 409） |
| `GET /api/projects/{id}/endpoints` | 接口列表，支持 `keyword`、`tag`、`method`、`page`、`pageSize` |
| `POST /api/projects/{id}/endpoints` | 新建接口（同项目内方法+路径重复 409） |
| `GET/PUT/DELETE /api/endpoints/{id}` | 接口详情 / 更新（必须带 `version`，过期 409 返回 `current`）/ 删除 |
| `GET /api/endpoints/{id}/doc?mask=true` | 单接口 Markdown |
| `GET /api/endpoints/{id}/curl?mask=true` | 单接口 cURL 示例 |
| `GET /api/endpoints/{id}/revisions` · `GET /revisions/{revId}` · `POST /revisions/{revId}/restore` | 历史版本查看与恢复 |
| `GET /api/projects/{id}/doc?mask=` | 项目 Markdown |
| `GET /api/projects/{id}/export?format=md\|zip\|jsonl&mask=` | 导出下载 |
| `POST /api/projects/{id}/import?mode=merge\|replace` | 导入 JSONL（纯文本请求体，上限 10MB） |
| `POST /api/curl/parse` | 解析 cURL `{ "curl": "..." }`（上限 256KB） |
| `POST /api/http/send` | 代理发包 `{ method, url, headers, body, timeoutMs }` |
| `/mcp` | MCP HTTP 端点 |

错误统一返回 `{ "error": "..." }`，HTTP 状态码语义使用 400/404/409/413/500。

---

## 目录结构

```
PostClient/
├─ src/
│  ├─ PostClient.Core/     模型、ULID、校验规则、Schema 推断/扁平化、cURL 分词与解析、cURL 生成、Markdown 导出
│  ├─ PostClient.Data/     SQLite 初始化与仓储（ProjectRepository、EndpointRepository）
│  └─ PostClient.Api/      Minimal API、导出/导入/代理发包、MCP 工具与 stdio 宿主、wwwroot（前端构建产物）
├─ tests/PostClient.Core.Tests/   xUnit 单元测试
├─ web/                    Vue 3 + Vite 前端
└─ PostClient.slnx
```

数据存储为单文件 SQLite（`projects` / `endpoints` / `endpoint_revisions`），备份直接复制 `.db` 文件即可（停服复制或用 SQLite 在线备份）。

---

## 测试与校验

```powershell
dotnet test tests/PostClient.Core.Tests          # 解析 / Schema / Markdown 单元测试
cd web; npx vue-tsc@3 --noEmit; npm run build    # 前端类型检查与构建
```
