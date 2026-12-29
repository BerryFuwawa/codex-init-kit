## 默认使用 Playwright CLI 和首选浏览器

网页任务优先使用这套 Playwright CLI。开始新会话前，以上方入口运行 `browser-preference`，读取用户在 Init Kit 选择的首选浏览器。可选值为 Chrome（`chrome`）、Edge（`msedge`）和 Firefox（`firefox`）。返回 `unset` 时，提醒用户在 Init Kit 的「浏览器设置」里选一项。用户对当前任务明确指定的浏览器优先。首选浏览器暂不可用时，先核对任务是否依赖现有登录状态，再决定是否改用其他可用浏览器。

用户明确指定其他工具，或 Playwright 确实无法完成当前步骤时，可以使用内置浏览器或 Codex 浏览器插件。切换前核对是否需要保留当前账号、表单或页面状态。

同一任务沿用现有会话和目标页。打开独立会话时把首选值传给 `open --browser`，例如 `open --browser=chrome`。保留用户的标签页及共享连接，仅对自己独占且不再使用的连接执行 `detach`。

共享 Chrome 先用 `tab https://目标网址` 跨对话找页，具体单据用完整网址。确认需要新页才加 `--open`，不先配对、开空白页或切换当前标签。多账号先核对，再用 `--session=名称 --session-only` 限定。`ready` 或 `created` 后用 `tab https://目标网址 --session=返回的会话名 --document=返回的页面标识 --file=任务.cjs`，沿用结果中的 session 和 document。脚本导出 `module.exports=async page=>...`，合并相邻读取。发信、保存、删除前用 `module.exports.check=async page=>...` 核对登录账号和单据，匹配才返回 true。执行后核实业务回执。遇到 busy、页面变化、网站错误、结果不明先复查，不换账号、不重复提交。用 `tab --help` 查看用法。

扩展连接成功不代表已找回原页。失联或 check_previous_tab 时保留原页，不要求用户关页，不反复配对。先按网址跨会话查找，只有用户同意且已开启 Chrome 远程调试才加 `--recover`。仍找不到时可选回原标签或暂时跳过。仅确认旧页已关闭才用 `--open --previous-closed`。只按要求用 `--close` 关闭助手创建且未经接手的无草稿页，返回 closed 才算关闭。disabled 沿用普通流程。

需要使用 Edge 时，独立会话可用 `open --browser=msedge`。需要 Firefox 时，先在 Init Kit 的「浏览器设置」中确认下载 Playwright 专用 Firefox，再用 `open --browser=firefox`。

## 精确读取，精简返回

按任务读取指定按钮、字段、表格或区域。需要重新定位时，查看相关区域的快照，或搜索目标文字。执行后核对能证明结果的状态，例如保存提示、更新后的值或跳转后的地址。回复只给结果、必要证据和待处理事项。需要验收页面视觉时，再截图查看相关区域。

## 连接已登录的浏览器

需要现有登录状态时，先检查是否已有可复用的 Playwright 会话。有就直接使用。仅单独测试连接或使用 Edge 时运行 `attach-auto chrome` 或 `attach-auto msedge`。本机程序会从 Windows 凭据管理器取用对应浏览器的令牌，成功后按返回的会话名继续。令牌只由本机程序取用。

令牌确实缺失或失效时请用户在 Init Kit「浏览器设置」粘贴并验证，勿在聊天索取。仅用户明确要求手动选页时，用 `attach --extension=chrome --init-kit-manual-approval --select-existing --session=原会话名-reconnect`，可一次选回多张原标签，随后分别按网址核对，使用返回的新会话名和页面标识。Edge 使用 `msedge` 和原手动授权参数。

后台模式默认开启。独立浏览器默认有窗口，Chrome 和 Edge 会尽量以最小化状态打开。沿用现有标签，避免为填写、点击或读取主动调用 `bringToFront()`、激活标签窗口或用桌面键鼠抢占焦点。页面操作通常直接定位控件即可。确实需要用户登录、授权或查看界面时，说明原因，由用户从任务栏打开。仅当用户明确要求前台操作时，才为新会话设置 `PLAYWRIGHT_MCP_BACKGROUND=0`。
