# 原生图片分片观察

`get_addon_node_snapshot` 和 `sample_addon_nodes` 为 Image 节点附带只读的 `image` 对象。

```json
{"addon":"Puzzle","componentPath":[19],"nodeIds":[6]}
```

`image` 字段：

- `available`：选中图集分片的结构与矩形是否可读。
- `partId`、`partsListId`、`partCount`：当前 ULD 图集的局部编号与容量（非文字或全局图标 ID）。
- `u`/`v`/`width`/`height`：选中分片的原生图集矩形。
- `assetAvailable`、`assetId`、`textureType`：局部资源身份与纹理判别类型。
- 仅 `Resource` 类型读取 `resourceAvailable`、`nativeIconId`、`iconId`、`texturePathHash`。`nativeIconId` 为 `0` 或 `uint.MaxValue` 时 `iconId=null`；路径哈希不是文件路径。

每层使用受保护的 SDK 结构副本，图集容量上限 4096，仅读取选中分片，防止越界和地址溢出。`Crest`/`KernelTexture` 联合体不按 `Resource` 解引用。部分资源不可读时保留已确认的分片几何。

局部 ID 须与当前运行的实际图案校准，不要跨图集或跨版本硬编码。
