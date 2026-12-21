# String IPC queries / 字符串 IPC 查询

The endpoint registry supports `Func<string, bool>`, `Func<string, bool?>`, and `Func<string, string>`. Arguments must be a JSON string (max 4096 characters); `null`, objects, and implicit conversions are refused. Nullable booleans preserve `null` instead of coercing unknown results to `false`. Invocation requires mutation access because providers may have side effects.

端点注册支持 `Func<string, bool>`、`Func<string, bool?>`、`Func<string, string>`。参数须为最多 4096 字符的 JSON 字符串，拒绝 `null`、对象及隐式转换；可空布尔保留 `null`。调用仍受变更权限控制。

Register using the provider's contract / 按提供方约定注册端点：

```json
{"pluginName":"DailyRoutines","methodName":"IsModuleEnabled","signature":"Func<string, bool?>"}
```

Call the registered endpoint / 调用已注册端点：

```json
{"pluginName":"DailyRoutines","methodName":"IsModuleEnabled","value":"AutoOutOnALimb"}
```

`value` sits directly in the tool's arguments object. Responses return `invoked` and the provider's result. Registration does not contact the provider or enable any module.

`value` 直接置于工具参数对象中，结果包含 `invoked` 与提供方返回值。注册端点不会调用提供方或启用模块。
