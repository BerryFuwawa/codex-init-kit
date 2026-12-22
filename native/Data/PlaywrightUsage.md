## 默认使用 Playwright CLI 和首选浏览器

网页任务优先使用这套 Playwright CLI。开始新会话前，以上方入口运行 `browser-preference`，读取用户在 Init Kit 选择的首选浏览器。可选值为 Chrome（`chrome`）、Edge（`msedge`）和 Firefox（`firefox`）。返回 `unset` 时，提醒用户在 Init Kit 的「浏览器设置」里选一项。用户对当前任务明确指定的浏览器优先。首选浏览器暂不可用时，先核对任务是否依赖现有登录状态，再决定是否改用其他可用浏览器。

用户明确指定其他工具，或 Playwright 确实无法完成当前步骤时，可以使用内置浏览器或 Codex 浏览器插件。切换前核对是否需要保留当前账号、表单或页面状态。

同一任务沿用现有会话。开始或重试前先查看会话和标签页，已有目标页就复用。打开独立会话时把首选值传给 `open --browser`，例如 `open --browser=chrome`。保留用户的标签页及共享连接，仅对自己独占且不再使用的连接执行 `detach`。

操作已打开的 Chrome 网页先用 `tab https://目标站点 --session=已有会话名`，默认会话 chrome。disabled 时沿用普通流程。ready 后加 `--file=任务.cjs` 在同站点互斥执行本地脚本（`module.exports=async page=>...`），先核对账号和页面。busy、重复页或结果不明时停下核实，不重发。已有网页不可见时不要反复配对、关页或重开。经用户同意并已开启 Chrome 远程调试时可加 `--recover`，也可请用户在扩展里选择原页。仅明确需要且确认不存在时加 `--open`，仅按要求对助手创建的无草稿页用 `--close`，返回 closed 才算关闭。

需要使用 Edge 时，独立会话可用 `open --browser=msedge`。需要 Firefox 时，先在 Init Kit 的「浏览器设置」中确认下载 Playwright 专用 Firefox，再用 `open --browser=firefox`。

## 精确读取，精简返回

按任务读取指定按钮、字段、表格或区域。需要重新定位时，查看相关区域的快照，或搜索目标文字。执行后核对能证明结果的状态，例如保存提示、更新后的值或跳转后的地址。回复只给结果、必要证据和待处理事项。需要验收页面视觉时，再截图查看相关区域。

## 连接已登录的浏览器

需要现有登录状态时，先检查是否已有可复用的 Playwright 会话。有就直接使用。需要新连接时，主动用上方入口运行 `attach-auto chrome` 或 `attach-auto msedge`。本机程序会从 Windows 凭据管理器取用对应浏览器的令牌，成功后按返回的会话名继续。令牌只由本机程序取用。

如果提示令牌缺失或连接失败，请用户在 Init Kit 的「Playwright CLI → 浏览器设置」中粘贴令牌并验证连接。不要在对话里索取令牌。用户明确要接管一个已打开的标签页，且当前会话无法使用该标签页时，可用 `attach --extension=chrome --init-kit-manual-approval`（Edge 用 `msedge`），由用户在扩展里授权并选择标签页。

后台模式默认开启。独立浏览器默认有窗口，Chrome 和 Edge 会尽量以最小化状态打开。沿用现有标签，避免为填写、点击或读取主动调用 `bringToFront()`、激活标签窗口或用桌面键鼠抢占焦点。页面操作通常直接定位控件即可。确实需要用户登录、授权或查看界面时，说明原因，由用户从任务栏打开。仅当用户明确要求前台操作时，才为新会话设置 `PLAYWRIGHT_MCP_BACKGROUND=0`。
