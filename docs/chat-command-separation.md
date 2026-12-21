# Chat and command separation

Use `slash_command` for game and plugin commands. `send_chat` prefixes the requested channel, so it rejects leading-slash text (including after leading whitespace), line breaks, and NUL before native delivery without rerouting or executing the text.

游戏或插件命令必须使用 `slash_command`。`send_chat` 会添加频道前缀，因此在原生发送前拒绝以斜杠开头的内容（含前导空白）、换行及 NUL，且不会静默改路由或执行。

Verification: `dotnet run --project tests/ChatInputTest` tests validation offline without dispatching input.
