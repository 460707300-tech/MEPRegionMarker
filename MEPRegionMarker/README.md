# MEPRegionMarker — 一键标记封闭区域管线

## 基本信息

| 项目 | 值 |
|------|-----|
| 名称 | 一键标记封闭区域管线 |
| 命名空间 | `MEPRegionMarker` |
| 当前版本 | v1.1 |
| 目标框架 | .NET Framework 4.8，x64 |
| Revit 版本 | Revit 2022（API 路径硬编码） |
| 项目目录 | `MEPRegionMarker\` |
| 输出 DLL | `bin\Debug\MEPRegionMarker.dll` |

Git 版本线：

```
84c6ed8  master   风管端点半圆判定
cd490ad          窗口自适应高度
dc6d644  v1.1    炸开区域 + 嵌套检测 + 串行处理
cc19b07          空间预过滤
3bb7703          v2 单区域独立判定 + 计时
d788121          联合区域判定（废弃）
73c3cc3  v1.0    原始版本
```

## 功能

在 Revit 楼层平面视图中：
- 选择 FilledRegion（封闭区域），支持多选
- 自动找出**完全落在**封闭区域内的机电构件
- 给这些构件写入指定的文字参数值（如"无关管线"）

支持的构件类别（12 类）：管道、软管、管件、管道附件、风管、软风管、风管管件、风管附件、电缆桥架、桥架配件、机械设备、电气设备。

---

## 运行原理

### 核心流程（Command.cs，10 步）

```
Step 1  检查视图 → 必须是 ViewPlan
Step 2  选择 FilledRegion → FilledRegionFilter 过滤器
Step 3  扫描文档中所有文字类型项目参数
Step 4  弹窗：选参数 + 填值
Step 5  确认框
Step 6  提取区域边界 → RegionBoundary.ExtractRegions()
Step 7  收集视图内所有机电构件 → CollectMEPElements()
Step 7.5 预计算每个构件的包围盒 → GetApproxBounds()
Step 8  按区域逐个判定 → ContainmentChecker
Step 9  写入参数值（Transaction）
Step 10 弹窗报告：数量 + 耗时 + 各区域明细
```

### 区域提取（Geometry.cs — ExtractRegions）

```
FilledRegion.GetBoundaries() → 多个 CurveLoop
  → 每个 Loop 三角化为一组 Edge
    → 形心法检测嵌套关系（大圈套小圈）
      → 嵌套：合并为环形区域（外边界 - 洞口）
      → 独立：各自成为单独区域
```

### 构件判定（Geometry.cs — ContainmentChecker）

- **线型构件**（管道/风管/桥架）：沿曲线等距采样（步长 = 半径×2，夹在 0.5~5 英尺）
  - 首尾端点：**半圆判定**——只检查朝向管内方向的半圆（7 个采样点）
  - 中间采样点：整圆判定（AnyRegionContains + 距边界 ≥ 半径）
- **点型构件**（设备/管件）：取 BoundingBox 四角 + 中心点，全部在区域内即通过

### 空间预过滤

构件 BoundingBox 与区域 BoundingBox 不相交 → 直接跳过，不进入详细判定。

### 性能

- 单区域：遍历范围内构件，秒级完成
- 多区域：每个区域只处理自己范围内的构件，N 区域 ≈ 1 区域时间

---

## 后续开发注意事项

### 编译依赖

- `RevitAPI.dll` + `RevitAPIUI.dll` 路径硬编码为 `C:\Program Files\Autodesk\Revit 2022\`
- 换 Revit 版本需修改 `.csproj` 中的 `<HintPath>`

### 判定算法

- **不要轻易改回整圆判定**：当前端点半圆逻辑是实测验证过的，整圆会导致端点近壁时漏标
- **不要轻易取消拆分**：ExtractRegions 的嵌套检测解决了多区域互相干扰问题
- 如果未来需要改动判定精度，调整 `CheckLinear` 中的采样间隔（`interval`）

### 窗口 UI

- 参数选择窗和进度条窗使用 `SizeToContent.Height` 自适应高度，不要改回硬编码
- 进度条窗的取消按钮需要在主线程通过 `Application.DoEvents()` 响应

### Revit API 注意事项

- `FilledRegion.GetBoundaries()` 返回的坐标系与构件 Location 坐标系一致
- `Curve.ComputeDerivatives(t, true)` 返回的 `BasisX` 是切向量
- 参数读写必须在 `Transaction` 内
- `FilteredElementCollector` 必须在主线程调用

### 常见问题

1. **"只标记了 93 个"** → 大概率是旧版单区域判定，升级到 v1.1 的 ExtractRegions
2. **风管端部漏标** → 确认使用端点半圆逻辑（v1.1 最新提交）
3. **窗口按钮显示不全** → 确认 `SizeToContent.Height` 生效
4. **切换到其他 Revit 版本** → 修改 .csproj 和 .addin 中的 DLL 路径
