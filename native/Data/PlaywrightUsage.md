## 默认使用 Playwright CLI 和首选浏览器

网页任务优先使用这套 Playwright CLI。开始新会话前，以上方入口运行 `browser-preference`，读取用户在 Init Kit 选择的首选浏览器。可选值为 Chrome（`chrome`）、Edge（`msedge`）和 Firefox（`firefox`）。返回 `unset` 时，提醒用户在 Init Kit 的「浏览器设置」里选一项。用户对当前任务明确指定的浏览器优先。首选浏览器暂不可用时，先核对任务是否依赖现有登录状态，再决定是否改用其他可用浏览器。

用户明确指定其他工具，或 Playwright 确实无法完成当前步骤时，可以使用内置浏览器或 Codex 浏览器插件。切换前核对是否需要保留当前账号、表单或页面状态。

同一任务沿用现有会话。开始或重试前先查看会话和标签页，已有目标页就复用。打开独立会话时把首选值传给 `open --browser`，例如 `open --browser=chrome`。登录跳转、需要并排对照或需要保留当前页面时再开新标签。结束时保留用户原有的标签页，接入日常浏览器后使用 `detach` 断开连接。

需要使用 Edge 时，独立会话可用 `open --browser=msedge`。需要 Firefox 时，先在 Init Kit 的「浏览器设置」中确认下载 Playwright 专用 Firefox，再用 `open --browser=firefox`。

## 精确读取，精简返回

按任务读取指定按钮、字段、表格或区域。需要重新定位时，查看相关区域的快照，或搜索目标文字。执行后核对能证明结果的状态，例如保存提示、更新后的值或跳转后的地址。回复只给结果、必要证据和待处理事项。需要验收页面视觉时，再截图查看相关区域。

## 连接已登录的浏览器

需要现有登录状态或用户指定的标签页时，先检查是否已有可复用的 Playwright 会话。有就直接使用。首次接入已安装 Playwright 扩展的 Chrome 时，用 `attach --extension=chrome --init-kit-manual-approval`，请用户在扩展界面授权并选择目标标签页。接入 Edge 时把 `chrome` 换成 `msedge`。连接超时先核对正确的浏览器用户配置、扩展状态和授权页面。

选择授权标签页完成本版的配对。等有可在本机安全传递配对令牌的入口后，再启用令牌自动连接。
