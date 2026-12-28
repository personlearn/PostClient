# PostClient · 接口管理平台

面向个人与小团队内网使用的接口文档管理工具：按项目管理接口，粘贴 cURL 自动生成结构化接口文档（字段表 + JSON 示例 + cURL 示例），支持导出 Markdown / zip / JSONL，支持在线发包调试，并通过 **MCP** 把接口能力暴露给 AI 助手（HTTP 与 stdio 两种传输）。

- 前端：Vue 3 + Vite + TypeScript + Element Plus + Pinia + markdown-it
- 后端：.NET 11（ASP.NET Core Minimal API）+ EF Core 11 + SQLite（WAL）+ ModelContextProtocol SDK
- 部署形态：本机单进程，前端构建产物由后端从 `wwwroot` 直接托管

---

## 快速开始

前置：.NET SDK 11、Node.js 22.12+。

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

首次访问会显示欢迎页，请按页面提示完成管理员登录。管理员首次成功登录后，欢迎页永久关闭；登录后可在右上角修改密码。

管理员通过“账户管理”创建账户、重置密码、启用或停用账户，并为普通用户勾选可访问项目。管理员可访问及管理全部项目；普通用户只可访问勾选项目，并管理其中的接口和文档，不能创建、编辑或删除项目，也不能管理账户。项目授权同时作用于 REST API 和 MCP，包括详情、历史版本、导入导出及搜索。

### 前端开发模式（可选）

后端跑在 5080 时，另开终端：

```powershell
cd web
npm run dev        # http://localhost:5173，/api 与 /mcp 代理到 5080
```

### IIS 部署

网站物理路径应指向 .NET 发布目录。项目的 `src/PostClient.Api/web.config` 会随发布保留，移除本站点的 `WebDAVModule` 和 `WebDAV` 处理程序，防止 IIS 提前拦截 API 的 `PUT` / `DELETE` 请求并返回 405。

IIS 子应用部署时，将 `/postclient` 等别名添加为「应用程序」，物理路径指向发布目录。前端会自动沿用 IIS 应用路径，根站点和子应用可共用同一份发布产物。重新部署时，先在 `web` 目录执行 `npm ci` 和 `npm run build`，再从仓库根目录运行 `dotnet publish src/PostClient.Api -c Release`，一起更新后端和 `wwwroot`，保留已有的 SQLite 数据和站点配置。

如果 IIS 报 `500.19 / 0x80070021`，且错误页「配置源」指向 `<modules>`，需要允许站点的 `web.config` 覆盖 `system.webServer/modules`。在本地开发机上，可以用管理员权限编辑 `%windir%\System32\inetsrv\config\applicationHost.config`，在 `<configSections>` 下找到 `system.webServer` 的 `modules` 声明，将 `overrideModeDefault="Deny"` 改为 `Allow`。现有站点和新建站点会继承此默认设置。

```xml
<section name="modules" allowDefinition="MachineToApplication" overrideModeDefault="Allow" />
```

`<system.webServer>` 下原有的 `<modules>…</modules>` 保存已启用的模块，需要保留。如果之前在 `<location path="">` 中额外加了 `<modules />`，只删除那一行。根路径的两份 `modules` 配置会导致 `500.19 / 0x8007000d`。

保存后可用 AppCmd 读取站点的生效配置，将 `postclient` 换成实际站点名称。

```powershell
& "$env:windir\System32\inetsrv\appcmd.exe" list config "postclient/" /section:system.webServer/modules
```

---

## 配置

`src/PostClient.Api/appsettings.json` 或环境变量：

| 配置项 | 环境变量 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `Urls` | `ASPNETCORE_URLS` | `http://localhost:5080` | 监听地址；内网共享可改为 `http://0.0.0.0:5080` |
| `Data:DbPath` | `POSTCLIENT_DB` | 程序目录 `data/postclient.db` | SQLite 文件绝对路径 |
| — | `POSTCLIENT_DATA_DIR` | — | 数据目录（未设 `DbPath`/`POSTCLIENT_DB` 时生效） |
| `Auth:JwtSigningKey` | `Auth__JwtSigningKey` | 空（自动生成） | 非空时至少 32 字节；未配置时随机生成并持久化到本地数据库，重启后沿用 |
| `Auth:TokenLifetimeHours` | `Auth__TokenLifetimeHours` | `8` | JWT 有效小时数，范围 1–168 |

除登录和首次欢迎信息接口外，`/api` 和 `/mcp` 均要求 `Authorization: Bearer <JWT>`；原有共享 API Key 不再提供访问权限。前端登录后自动携带 JWT，令牌保存在当前标签页的 sessionStorage。退出登录、修改密码、管理员修改账户权限或停用/删除账户后，旧令牌立即失效（账户更新会撤销该账户的全部会话）。账户密码以哈希保存，API 不返回密码哈希和令牌版本。欢迎信息在管理员首次成功登录前加密暂存，响应禁止缓存，登录成功即删除临时信息并永久关闭欢迎页；升级已有账户的数据库不会重新开启欢迎页。

JWT 配置示例（签名密钥建议通过环境变量设置，真实值不要提交 Git）：

```json
"Auth": {
  "JwtSigningKey": "",
  "TokenLifetimeHours": 8
}
```

---

## 项目权限

管理员在「账户管理」中按项目勾选权限。「查看和调试」允许浏览接口详情、查看历史、导出文档和在线调试。「编辑接口」还允许新建、修改、删除、导入和恢复历史版本。项目设置和账户管理由管理员操作。HTTP API 与 MCP 使用同一套项目权限。

升级后，普通账户已有的项目权限会保留为「查看和调试」。管理员可以按需补勾「编辑接口」。接口列表打开详情页，有编辑权限的用户可点「编辑接口」进入编辑页。

## 数据库与 EF Core 迁移

实体映射集中在 `src/PostClient.Data/PostClientDbContext.cs`，结构变更记录在 `src/PostClient.Data/Migrations`。项目、接口、历史版本、账户和项目授权的查询与写入均通过 EF Core；每次仓储操作创建独立上下文，HTTP 和 stdio MCP 可同时访问同一数据库。

Web 和 stdio 启动时自动执行待应用的迁移。初始迁移兼容旧版 SQLite 数据库，会保留已有记录并补齐缺少的表、索引及迁移历史；后续结构调整通过新增迁移管理。升级时继续使用原数据库文件。

修改实体映射后，从仓库根目录执行：

```powershell
cd src/PostClient.Api
dotnet tool restore
dotnet ef migrations add DescribeSchemaChange --project ../PostClient.Data --startup-project . --output-dir Migrations
dotnet ef migrations has-pending-model-changes --project ../PostClient.Data --startup-project .
```

生成的迁移、Designer 文件和模型快照一起提交 Git。需要在启动前手动应用到指定数据库时，使用：

```powershell
dotnet ef database update --project ../PostClient.Data --startup-project . -- --db-path "C:/path/to/postclient.db"
```

设计时工厂只提供 EF 上下文，不启动 Web/MCP 或创建管理员。首次迁移使用兼容旧库的建表脚本；业务仓储不再维护 SQL 字符串。

---

## 功能说明

### 项目与接口

- 每个项目有名称、唯一标识 `key`（`^[a-z0-9][a-z0-9_-]{0,31}$`）、可选 Base URL、描述。
- 接口包含：方法、路径（`{id}` 自动识别为 Path 参数）、分组、多个标签、状态、摘要、Markdown 描述、认证（none / bearer / basic）、请求头、Path/Query 参数、请求体（none / json / urlencoded / multipart / raw）、响应列表。
- 分组用于组织接口，标签可跨分组用于筛选。每个接口最多 20 个标签，每个标签最多 50 个字符。
- JSON 请求体/响应支持两种编辑方式：直接改字段表，或填写示例 JSON 后「从示例生成字段」自动推断类型与层级（重新生成时保留已有字段说明与必填标记）。
- 接口的请求/响应/说明正文或项目文档正文发生变化时生成版本快照，可查看与恢复历史版本；只修改接口名称、分组、标签、状态、排序，或只修改项目文档标题、类型、标签、置顶状态时保留当前版本号，不新增历史快照。保存使用乐观锁，遇到他人修改返回 409 并提示加载最新版本。

### 从 cURL 导入

项目页点「从 cURL 导入」，粘贴浏览器 Copy as cURL（bash / cmd）或 PowerShell 续行格式的命令，解析为方法、路径、Query、请求头、认证与请求体（JSON 自动推断字段表），确认名称、分组和标签后保存。无法识别的参数会以 warning 提示，不会被静默丢弃。

### Markdown 文档与导出

- 单接口文档、项目文档均可实时预览，可勾选「脱敏敏感请求头」（`Authorization` / `Cookie` 等）。
- 「文档与导出」可按标签筛选预览和下载。选中多个标签时，只包含同时具有这些标签的接口。
- 下载格式：
  - `.md`：`{projectKey}-api.md` 单文件文档（目录 + 分组 + 接口详情 + cURL 示例）
  - `.zip`：`{projectKey}-docs.zip` 文档包（`index.md` + 分组目录 + 每个接口一个 `METHOD-NAME.md`）
  - `.jsonl`：`{projectKey}-endpoints.jsonl` 每行一个 `{"projectKey":..,"endpoint":{..}}`
- 支持 JSONL 导入（`merge` 按「方法 + 路径」新增或更新；`replace` 先清空当前项目），整批在单个事务内完成，任意行失败全部回滚。

### 项目环境

管理员可以在「编辑项目」保留默认 Base URL，并添加有名称的环境及其 Base URL，例如测试、预发布和生产。项目的「文档与导出」可按环境预览和下载 Markdown、ZIP。接口详情和在线调试共用项目的环境选择，调试面板也可以临时修改地址。

项目和接口的文档 API、项目的 Markdown/ZIP 导出以及接口的 cURL API 可传 `environment` 查询参数。MCP 的 `list_projects` 返回 `environments`，`get_project_doc` 可传 `environment` 选择地址。省略环境时使用默认 Base URL。

在项目页点击「环境变量」可维护通用变量，也可以为测试、生产等环境添加或覆盖同名变量。接口定义的 Token 或请求头输入框可从「变量」下拉选择，例如在 Bearer Token 输入框填 `{token}`，或在 Authorization 请求头填 `Bearer {token}`。

配置值加密存放。拥有项目调试权限的成员在发包时可以使用变量值，浏览器发送会在请求时取得所引用的值。文档、导出及 MCP 接口定义使用占位符。发送前会解析认证、请求头、Path/Query 参数的值、表单值、原始请求体和 JSON 字符串值。切换环境会优先取该环境的同名变量，缺少覆盖时取通用值。

### 在线调试

接口详情页「在线调试」标签页：按接口定义自动带出 Path / Query / Header / 请求体 / 认证，修改 Base URL 后即可发送。默认突出「浏览器发送」，直接使用使用者本机的网络、VPN 和 DNS；可切换「服务器发送」，使用后端服务器的网络环境代发。两种方式均限制 `http`/`https`、默认超时 30s、响应体超过 2MB 截断并标记。不支持页面内发送 multipart 文件表单（可复制 cURL 在终端执行）。

浏览器发送要求目标接口允许本站跨域（CORS）访问；HTTPS 页面访问 HTTP 接口、证书错误或浏览器本地网络访问策略也可能拦截请求。默认不携带 Cookie，可勾选「携带目标站点 Cookie」，但仍受浏览器 Cookie 策略限制，目标接口也须明确允许本站来源和携带凭据。Cookie、Host、Origin 等受限请求头无法手动填写发送；响应头仅显示浏览器允许读取的部分。调试使用接口配置的认证信息，不会自动携带 PostClient 的登录令牌；浏览器发送失败时不会自动改由服务器重发。

---

## MCP 接入

已暴露 11 个工具：`list_projects`、`list_endpoints`、`search_endpoints`、`get_endpoint`、`get_project_doc`、`parse_curl`、`create_endpoint`（支持 `curl` 文本、结构化 `endpoint` 或两者叠加）、`update_endpoint`（必须带 `version`，冲突返回当前版本）、`delete_endpoint`（必须 `confirm=true`）、`sync_endpoints`、`list_endpoint_revisions`。

### 方式一：HTTP（流式）

- 服务已在运行时直接连：`http://localhost:5080/mcp`
- IIS 端口为 60010 时使用 `http://localhost:60010/mcp`，部署在 `/postclient` 子应用时使用 `http://localhost:60010/postclient/mcp`。先登录网页，点击右上角“复制 MCP 令牌”，配置下方 Authorization；令牌过期后需重新登录获取。
- 通用 MCP 客户端配置示例：

```json
{
  "mcpServers": {
    "postclient": {
      "type": "http",
      "url": "http://localhost:5080/mcp",
      "headers": { "Authorization": "Bearer <登录获得的 JWT>" }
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
      "env": {
        "POSTCLIENT_DB": "C:\\path\\to\\postclient.db",
        "POSTCLIENT_MCP_TOKEN": "<登录获得的 JWT>"
      }
    }
  }
}
```

stdio 模式需要连接与登录服务相同的数据库（以及相同的 `Auth__JwtSigningKey`，如果显式配置过），会校验 `POSTCLIENT_MCP_TOKEN` 并遵守账户项目权限；未提供有效 JWT 时拒绝启动。日志写到 stderr（Warning 及以上），stdout 只用于 MCP 协议帧。建议先用 `dotnet publish src/PostClient.Api -c Release -o publish` 再指向 `publish\PostClient.Api.dll`。

MCP 使用 `group` 表示分组，旧 `tag` 仍可用。同一调用内两者都有值时，`group` 优先。`tags` 是独立的标签数组，筛选时要求接口包含全部指定标签。保存时用 `group: ""` 清除分组，用 `tags: []` 清除标签。更新时省略 `tags` 会保留原标签。分组在 MCP 响应中同时以 `group` 和 `tag` 返回，便于旧客户端读取。

| MCP 工具 | 参数及返回 |
| --- | --- |
| `create_endpoint` | `projectKey`、`curl` 或 `endpoint`，可选 `name`、`group`、`tag`、`tags`、`changeNote`、`maskSecrets`。`endpoint` 内也可提供 `group`、`tag`、`tags` 和 `changeNote`。 |
| `get_endpoint` | 通过 `id` 或 `projectKey` + `method` + `path` 取得完整定义。响应中的 Schema 和 JSON 示例返回结构化对象；历史字符串格式会自动兼容。可选 `maskSecrets`。 |
| `update_endpoint` | 提交完整 `endpoint`，包含 `id` 和当前 `version`；也可传 `endpoint.patch` 只修改指定字段，未出现的字段保留，`responses` 按 `status` 合并。可选 `group`、`tag`、`tags`、`changeNote`、`maskSecrets`。冲突返回 `code`、`currentVersion`、`submittedVersion`、`currentEndpoint` 和 `changedFields`，并保留旧的 `current` 字段。 |
| `list_endpoints`、`search_endpoints`、`get_project_doc` | 可传 `group`（`tag` 为旧别名）和 `tags` 筛选。`search_endpoints` 可以只传分组或标签。 |
| `get_project_document` | 默认读取全文；可选 `section` 读取 Markdown 标题章节、`keyword` 读取命中段落、`maxChars` 限制正文长度、`includeMetadata` 返回局部读取元数据。原有只传 `id` 的调用保持不变。 |
| `sync_endpoints` | 按 `projectKey` 同步 1–100 条 `items`，默认 `mode: "preview"`，用 `mode: "commit"` 提交。可提供公共 `changeNote`。 |
| `list_endpoint_revisions` | 传接口 `id`，返回 `endpointId` 和 `revisions`。每条记录含 `version`、`createdAt`、`changedBy`（保存时的用户名）和 `changeNote`（有备注时返回）。历史数据可能缺少操作人和备注。 |

`create_endpoint`、`get_endpoint`、`update_endpoint` 使用相同的成功结构。下面是一个无参数的接口示例。

```json
{
  "projectKey": "sales",
  "projectName": "销量提报",
  "baseUrl": "https://api.example.com",
  "endpoint": {
    "id": "01M9Z16P1FJQNVB85Q3A302X3F",
    "projectId": "01M9Z16P1FJQNVB85Q3A302X00",
    "name": "查询销量批次",
    "method": "GET",
    "path": "/api/sales/batches",
    "group": "miniprogarm",
    "tag": "miniprogarm",
    "tags": ["销量精确提报"],
    "status": "active",
    "sortOrder": 0,
    "version": 1,
    "createdAt": "2026-12-18T06:00:00.000Z",
    "updatedAt": "2026-12-18T06:00:00.000Z",
    "request": { "headers": [], "pathParams": [], "queryParams": [], "body": { "type": "none" }, "auth": { "type": "none" } },
    "responses": []
  }
}
```

需要展示或分享返回值时，可传 `maskSecrets: true`，对结构化认证令牌、密码以及 Authorization、Cookie、API Key 等敏感头示例脱敏。单条更新的 `current` 冲突结果也受此选项控制，默认返回原定义以兼容已有调用。脱敏结果用于阅读，提交修改时应使用可写的完整定义。批量结果只返回状态、版本和变化的字段名，适合直接展示。`get_project_doc` 仍支持 `maskSecrets: true`。备注写一两句话，说明改动、默认行为以及调用方是否需要调整。备注最长 1000 字符。

请求体和响应定义中的 `schema` 推荐直接传 JSON 对象；历史数据中的 JSON 字符串仍可读取和导出，保存时会校验并规范化。响应 Schema 会递归生成字段表，支持嵌套对象、数组对象、必填字段、枚举、格式和描述；`example` 传对象或数组时会按 JSON 代码块展示，避免双重序列化。

### 单接口局部更新示例

只修改响应说明时，可以保留当前版本并在 `endpoint.patch` 中提交需要变更的字段：

```json
{
  "endpoint": {
    "id": "01M9Z16P1FJQNVB85Q3A302X3F",
    "version": 7,
    "patch": {
      "responses": [
        { "status": 200, "description": "新的响应说明" }
      ]
    }
  }
}
```

`patch` 未出现的字段保持原值；`tags: []` 会清空标签；`responses` 按状态码合并，传空数组会清空响应定义。版本过期时请读取 `currentEndpoint`，合并后使用新的 `version` 重试。

### 批量同步示例

先在 MCP 客户端调用 `sync_endpoints`，把 `sales` 换成 `list_projects` 返回的项目标识。如果已有同方法、同路径的接口，先用 `get_endpoint` 读取其完整定义，再把变更合并到 `items[].endpoint`。批量同步按完整定义写入，并保留接口 ID 与版本历史。两个模式都需要项目的编辑权限。同批重复的方法和路径以首条为准，后续重复项返回 `error`。

```json
{
  "projectKey": "sales",
  "mode": "preview",
  "changeNote": "新增可选参数 IsDifferenceReport，1 表示差异提报，0 表示普通提报，省略时按 0 保存。",
  "items": [
    {
      "endpoint": {
        "name": "新增销量批次",
        "method": "POST",
        "path": "/api/sales/batches",
        "group": "miniprogarm",
        "tags": ["销量精确提报"],
        "request": { "body": { "type": "json", "example": { "IsDifferenceReport": 0 } } }
      }
    },
    {
      "changeNote": "省略或传 null 保留原值，显式传 0 可取消差异提报标记。",
      "endpoint": {
        "name": "修改销量批次",
        "method": "PATCH",
        "path": "/api/sales/batches/{id}",
        "group": "miniprogarm",
        "tags": ["销量精确提报"],
        "request": { "body": { "type": "json", "example": { "IsDifferenceReport": 1 } } }
      }
    }
  ]
}
```

预览按输入顺序给出 `created`、`updated`、`skipped` 或 `error`。例如第一条预计新增、第二条预计更新 `request.body`，`expectedVersion` 分别是 `0` 和 `3`。提交时复用相同接口定义，改成 `"mode": "commit"`，并分别在对应条目填 `"expectedVersion": 0` 和 `"expectedVersion": 3`。`0` 表示预期新增，更新则填写预览返回的当前版本。`index` 从 `0` 开始。预览里的 `version` 是当前版本，提交成功时则是保存后的版本。

```json
{
  "projectKey": "sales",
  "mode": "commit",
  "items": [
    {
      "index": 0,
      "status": "created",
      "method": "POST",
      "path": "/api/sales/batches",
      "endpointId": "01M9Z16P1FJQNVB85Q3A302X3F",
      "version": 1,
      "expectedVersion": 0,
      "changedFields": []
    },
    {
      "index": 1,
      "status": "conflict",
      "method": "PATCH",
      "path": "/api/sales/batches/{id}",
      "endpointId": "01M9Z16P1FJQNVB85Q3A302X4F",
      "version": 4,
      "expectedVersion": 4,
      "currentVersion": 4,
      "changedFields": ["request.body"],
      "error": "版本已变化，请检查当前接口后重试此条"
    }
  ]
}
```

冲突只影响对应条目。用 `get_endpoint` 读取其最新定义，合并改动后填入新的 `expectedVersion`，即可只重试这一条。已保存过的相同内容重复提交会得到 `skipped` 和现有版本。仅修改备注也会跳过。单项 `changeNote` 优先于 `endpoint.changeNote`，其次使用批次公共备注。传空字符串可覆盖公共备注并留空。

`create_endpoint` 的 `curl` 用法示例：传入一段 `curl 'https://api.example.com/api/v1/items' -H 'Content-Type: application/json' -d '{"sku":"A1","qty":2}'`，即可解析并保存为接口（方法、路径、字段表、示例一并生成）。

---

## REST API 摘要

| 方法与路径 | 说明 |
| --- | --- |
| `GET /api/auth/setup` | 首次使用状态（匿名访问，管理员首次登录后关闭欢迎信息） |
| `POST /api/auth/login` | `{ username, password }` 登录，返回 `{ token, expiresAt, user }` |
| `GET /api/auth/me` | 当前账户及项目授权 |
| `POST /api/auth/logout` | 撤销当前账户全部登录令牌 |
| `POST /api/auth/password` | `{ currentPassword, newPassword }` 修改自己的密码并撤销旧令牌 |
| `GET/POST /api/users` | 管理员列出/创建账户 |
| `PUT/DELETE /api/users/{id}` | 管理员编辑/删除账户；编辑字段为 `username, password, role, enabled, projectIds`，密码留空保留原密码 |
| `GET /api/projects` | 项目列表（含接口数量） |
| `POST /api/projects` · `GET/PUT/DELETE /api/projects/{id}` | 项目增删改查（重名 409） |
| `GET /api/projects/{id}/endpoints` | 接口列表，支持 `keyword`、`tag`（分组）、`tags`、`method`、`page`、`pageSize` |
| `POST /api/projects/{id}/endpoints` | 新建接口，可传 `changeNote`（同项目内方法+路径重复 409） |
| `GET/PUT/DELETE /api/endpoints/{id}` | 接口详情 / 更新（必须带 `version`，可传 `changeNote`，过期 409 返回 `current`）/ 删除 |
| `GET /api/endpoints/{id}/doc?mask=true` | 单接口 Markdown |
| `GET /api/endpoints/{id}/curl?mask=true` | 单接口 cURL 示例 |
| `GET /api/endpoints/{id}/revisions` · `GET /revisions/{revId}` · `POST /revisions/{revId}/restore` | 历史版本查看与恢复，列表返回备注及操作人 |
| `GET /api/projects/{id}/doc?mask=` | 项目 Markdown，可传 `tags` 筛选 |
| `GET /api/projects/{id}/export?format=md\|zip\|jsonl&mask=` | 导出下载，可传 `tags` 筛选 |
| `POST /api/projects/{id}/import?mode=merge\|replace` | 导入 JSONL（纯文本请求体，上限 10MB） |
| `POST /api/curl/parse` | 解析 cURL `{ "curl": "..." }`（上限 256KB） |
| `POST /api/http/send` | 代理发包 `{ method, url, headers, body, timeoutMs }` |
| `/mcp` | MCP HTTP 端点 |

HTTP 筛选多个标签时重复传参，例如 `?tags=订单&tags=已上线`。

业务错误返回 `{ "error": "..." }`；未登录/令牌失效返回 401，无权限返回 403，登录尝试过于频繁返回 429。其他状态码包括 400/404/409/413/500。

---

## 目录结构

```
PostClient/
├─ src/
│  ├─ PostClient.Core/     模型、ULID、校验规则、Schema 推断/扁平化、cURL 分词与解析、cURL 生成、Markdown 导出
│  ├─ PostClient.Data/     EF Core 上下文、实体映射、Migrations 与项目/接口/账户仓储
│  └─ PostClient.Api/      Minimal API、导出/导入/代理发包、MCP 工具与 stdio 宿主、wwwroot（前端构建产物）
├─ tests/PostClient.Core.Tests/   xUnit 核心单元测试
├─ tests/PostClient.Api.Tests/    旧库迁移、事务、并发、登录、JWT、权限和 HTTP MCP 集成测试
├─ web/                    Vue 3 + Vite 前端
└─ PostClient.slnx
```

业务与账户数据存储于 SQLite（项目、接口、历史版本、账户、项目授权及自动生成的 JWT 签名密钥），可停服复制 `.db` 文件或用 SQLite 在线备份。升级时保留现有数据库，启动时会自动执行 EF Core 迁移。数据库旁的 `postclient-keyring` 目录用于保护临时欢迎信息，同机迁移时一并保留；Windows 上密钥使用本机 DPAPI 保护。数据库、密钥目录、附属文件、备份及发布产物已加入 `.gitignore`。

---

## 测试与校验

```powershell
dotnet test tests/PostClient.Core.Tests          # 解析 / Schema / Markdown 单元测试
dotnet test tests/PostClient.Api.Tests           # 独立临时数据库验证旧库迁移、事务回滚、并发、登录授权及 MCP 隔离
cd web; npx vue-tsc@3 --noEmit; npm run build    # 前端类型检查与构建
```
