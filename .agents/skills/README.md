# 项目 Skill 组合（正时 WMS）

Antigravity 会自动发现本目录下的 skill：平时只加载每个 skill 的 `description`，任务匹配时才读取全文。

| Skill | 何时使用 |
|---|---|
| [token-efficient-workflow](token-efficient-workflow/SKILL.md) | 任何探索、排查、构建或测试之前：规定定位代码、裁剪输出、处理中文乱码、使用子代理的方式 |
| [wms-domain](wms-domain/SKILL.md) | 涉及出库、入库、库存、应收、回款、承兑、开票、报价的业务规则和数据问题 |
| [gozero-api-dev](gozero-api-dev/SKILL.md) | `api/` 后端接口开发（go-zero、goctl、MongoDB 事务、测试） |
| [web-crud-page](web-crud-page/SKILL.md) | `web/` 管理后台页面、接口封装、菜单和按钮权限 |
| [wms-deploy](wms-deploy/SKILL.md) | 用户明确要求时，执行生产部署和回滚（服务器信息在本机 `GEMINI.md`） |

## 外部工具（安装在本机，不在仓库中）
| 工具 | 安装位置 | 状态 |
|---|---|---|
| Serena | `~/.local/bin/serena.exe`（uv tool），全局 MCP 已注册；项目配置 `.serena/project.yml` | 已启用 |
| Context7 | 插件 | 已启用 |
| zero-skills | `~/.gemini/config/skills/zero-skills` | 已启用（优先级低于本目录的 skill） |
| RTK OSS v1.2.0 | `~/agent-tools/bin/rtk.exe` | 已下载，未启用 hook |
| mcp-zero | `~/agent-tools/bin/mcp-zero.exe` | 已编译，未注册（不支持项目自定义模板） |
| ai-context | `~/agent-tools/ai-context` | 仅克隆作参考（内容与 zero-skills 重叠） |

新的开发机需要重新安装这些工具，可参考 `token-efficient-workflow` 第 7 节。

## 维护约定
- 业务规则或代码约定变化时，同步更新对应的 SKILL.md，尤其是 `wms-domain` 中标注的"已知缺陷"，修复后要删掉。
- 不要在本目录中写入服务器 IP、密钥、账号等敏感信息，这类信息统一放在被 git 忽略的 `GEMINI.md` 中。
