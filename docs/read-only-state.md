# 地图、连线与装备属性只读查询

这五个只读工具不修改游戏状态、不安装 hook、不需要变更权限。游戏内结构读取在框架线程通过已安装 SDK 的完整结构复制和有界数组完成；不可读或布局不符时返回未知。

| 工具 | 输入与用途 | 边界 |
| --- | --- | --- |
| `convert_map_coordinates` | `mapId`、`sourceSpace=world/map/texture`、`position`，在三个坐标空间间转换。 | `world` 用 x/z（可选 y）；`map`/`texture` 用 x/y，不推测高度或楼层。离线可读表时也可用。 |
| `get_map_flags` | 读取当前原生地图旗标及所属地图、区域。 | `XFloat`/`YFloat` 为世界 X/Z，高度未知。原生 `MapMarkerBase` 的 X/Y 单独保留，不作纹理像素转换。区分无旗标与代理不可读。 |
| `find_nearest_aetheryte` | 按区域内世界平面距离排序（默认当前位置、主水晶、最多 5 项）。 | 用同区域 `Level` 坐标，缺失时仅在 `MapMarker` 纹理唯一匹配时回退。不含寻路、可达性或费用。`unlockedOnly=true` 需已有传送列表（城市碎片解锁状态未知），不刷新列表。 |
| `get_character_tethers` | 当前角色或完整 `gameObjectId` 字符串；`direction=both/outgoing/incoming`。 | 最多扫描 2048 对象槽位、返回 100 条。保留原生连接槽、64 位 ID、原始进度字节和未解析目标。 |
| `get_item_stat_breakdown` | 二选一：模板 `itemId/isHq`，或槽位 `container/slot/expectedItemId`。 | 槽位仅限已加载的随身包、装备和兵装库；`expectedItemId` 含 HQ 编码。返回基础、HQ、魔晶石原值/有效值/溢出和上限输入。 |

坐标与装备示例：

```json
{"mapId":364,"sourceSpace":"world","position":{"x":-107.2,"y":16.02,"z":-40.17}}
```

```json
{"itemId":47184,"isHq":true}
```

```json
{"container":"EquippedItems","slot":2,"expectedItemId":1047184}
```

查询实际槽位前先读取装备/物品栏获取物理槽位与品质编码 ID（不要用界面排序）。模板不会代入角色已有物品的魔晶石。

属性上限公式：`roundAwayFromZero(ItemLevel值 × 装备部位千分比 × 职能百分比 / 100000)`，HQ 特殊数值加在基础属性上。五个魔晶石槽位全部检查（含中间空槽）；缺失魔晶石行/等级或不一致上限时保持未知，不用部分和代替。固有数值不被魔晶石上限截断。

结果表示**未同步的物品数据表与普通魔晶石属性**，不含等级/品级同步、古武自定义分配、特殊/套装效果、耐久、食物、药品或职业特性。`complete` 仅表示受支持范围完整；同时检查 `unknown`、`materiaComplete`、`unknownSources`、`unknownLocations`、`truncated`。

参考：坐标转换使用 Dalamud SDK [MapUtil](https://github.com/goatcorp/Dalamud/blob/master/Dalamud/Utility/MapUtil.cs) 与 [MapCoordinates](https://github.com/xivapi/ffxiv-datamining/blob/master/docs/MapCoordinates.md)；属性字段与舍入规则见 [ItemStats](https://github.com/xivapi/ffxiv-datamining/blob/master/docs/ItemStats.md)。无 ECommons 运行时依赖。
