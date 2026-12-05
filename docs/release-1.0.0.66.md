## 简体中文

- `get_game_objects` 和 `find_game_object` 在角色未登录时也能读取当前对象表。查询结果取决于客户端此时实际加载的对象。
- 距离字段和 `maxDistance` 仍需要本地玩家。没有本地玩家时，列表中的 `playerPosition` 为 `null`，对象省略 `distance`，带距离筛选的请求返回 `local player not loaded`。
- 本地 Debug 和 Release 构建通过，插件加载 282/282、协议 98/98、发布回归 14/14。已在未登录的国服客户端核对运行构建，验证对象枚举、按 `gameObjectId` 查找、名称未命中和距离筛选提示。按名称和 `entityId` 命中的路径由离线用例覆盖。

## English

- `get_game_objects` and `find_game_object` can read the current object table while logged out. Results depend on what the client has loaded.
- Distance fields and `maxDistance` still require a local player. Without one, the listing returns `playerPosition: null` and omits `distance` on objects. A request with a distance filter returns `local player not loaded`.
- Local Debug and Release builds passed, along with 282/282 plugin load, 98/98 protocol, and 14/14 release regression checks. On a logged-out CN client, the matching running build verified object listing, lookup by `gameObjectId`, an unmatched name, and the distance-filter response. Offline cases cover successful lookups by name and `entityId`.
