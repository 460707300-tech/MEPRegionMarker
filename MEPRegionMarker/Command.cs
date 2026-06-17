using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace MEPRegionMarker
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class Command : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData,
            ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;
            View activeView = doc.ActiveView;

            // ---- Step 1: 检查活动视图是否为平面视图 ----
            if (!(activeView is ViewPlan))
            {
                TaskDialog.Show("一键标记封闭区域管线",
                    "请切换到楼层平面视图。\n\n"
                    + "插件运行前请先添加一个文字类型的项目参数（如「无关管线」）。");
                return Result.Failed;
            }

            // ---- Step 2: 选择封闭区域（FilledRegion） ----
            IList<Reference> refs;
            try
            {
                refs = uidoc.Selection.PickObjects(
                    ObjectType.Element,
                    new FilledRegionFilter(),
                    "请选择封闭区域（FilledRegion）\n"
                    + "支持：点选 / 框选 / Ctrl加选 / Shift减选\n"
                    + "选完后按 ESC 或 Finish 结束");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }

            if (refs == null || refs.Count == 0)
            {
                TaskDialog.Show("一键标记封闭区域管线", "未选择任何封闭区域，请重新运行。");
                return Result.Cancelled;
            }

            List<FilledRegion> filledRegions = refs
                .Select(r => doc.GetElement(r.ElementId))
                .OfType<FilledRegion>()
                .ToList();

            if (filledRegions.Count == 0)
            {
                TaskDialog.Show("一键标记封闭区域管线", "所选元素中没有封闭区域。");
                return Result.Failed;
            }

            // ---- Step 3: 获取文字类型项目参数列表 ----
            List<string> paramNames = GetTextParameterNames(doc);
            if (paramNames.Count == 0)
            {
                TaskDialog.Show("一键标记封闭区域管线",
                    "未找到任何文字类型的项目参数。\n\n"
                    + "请先在「管理」→「项目参数」中添加一个文字类型参数（如「无关管线」）。");
                return Result.Failed;
            }

            // ---- Step 4: 弹窗选参数 + 输入参数值 ----
            var paramDialog = new ParameterInputWindow(paramNames);
            bool? dlgResult = paramDialog.ShowDialog();
            if (dlgResult != true)
                return Result.Cancelled;

            string paramName = paramDialog.SelectedParameterName;
            string paramValue = paramDialog.ParameterValue;

            if (string.IsNullOrEmpty(paramName))
            {
                TaskDialog.Show("一键标记封闭区域管线", "未选择项目参数。");
                return Result.Failed;
            }

            if (string.IsNullOrEmpty(paramValue))
            {
                TaskDialog.Show("一键标记封闭区域管线", "参数值不能为空。");
                return Result.Failed;
            }

            // ---- Step 5: 确认框 ----
            var confirm = TaskDialog.Show("一键标记封闭区域管线",
                "本插件只标记完全落在封闭区域内的构件，是否继续？",
                TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
                TaskDialogResult.Yes);

            if (confirm != TaskDialogResult.Yes)
                return Result.Cancelled;

            // ---- Step 6: 构建区域边界 + 合并相邻区域 ----
            var regions = new List<RegionBoundary>();
            foreach (var fr in filledRegions)
                regions.AddRange(RegionBoundary.ExtractRegions(fr));

            if (regions.Count == 0)
            {
                TaskDialog.Show("一键标记封闭区域管线", "无法读取封闭区域的边界。");
                return Result.Failed;
            }

            int beforeMerge = regions.Count;
            regions = RegionBoundary.MergeAdjacent(regions);
            if (regions.Count < beforeMerge)
            {
                TaskDialog.Show("一键标记封闭区域管线",
                    $"检测到 {beforeMerge - regions.Count} 组区域共边，已自动合并。\n合并后共 {regions.Count} 个区域。");
            }

            // ---- Step 7: 收集当前视图内所有机电构件 ----
            List<Element> mepElements = CollectMEPElements(doc, activeView);

            if (mepElements.Count == 0)
            {
                TaskDialog.Show("一键标记封闭区域管线", "当前视图中未找到机电构件。");
                return Result.Failed;
            }

            // ---- Step 7.5: 预计算每个构件的包围盒（只算一次） ----
            var elemBounds = new (Element elem, double minX, double minY, double maxX, double maxY)[mepElements.Count];
            for (int i = 0; i < mepElements.Count; i++)
            {
                var b = GetApproxBounds(mepElements[i]);
                elemBounds[i] = (mepElements[i], b.minX, b.minY, b.maxX, b.maxY);
            }

            // ---- Step 8: 按区域逐个判定 + 标记（空间预过滤 + 进度条 + 计时） ----
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var markedIds = new HashSet<ElementId>();
            var regionStats = new List<string>();

            // 先统计总工作量（各区域候选数之和）
            int totalWork = 0;
            var regionCandidates = new List<Element>[regions.Count];
            for (int ri = 0; ri < regions.Count; ri++)
            {
                var candidates = new List<Element>();
                foreach (var eb in elemBounds)
                {
                    if (regions[ri].IntersectsBounds(eb.minX, eb.minY, eb.maxX, eb.maxY))
                        candidates.Add(eb.elem);
                }
                regionCandidates[ri] = candidates;
                totalWork += candidates.Count;
            }

            var progressWin = new ProgressWindow(totalWork);
            progressWin.Show();

            int processed = 0;
            bool cancelled = false;

            for (int ri = 0; ri < regions.Count; ri++)
            {
                var checker = new ContainmentChecker(new List<RegionBoundary> { regions[ri] });
                var candidates = regionCandidates[ri];
                int regionMarked = 0;

                for (int ei = 0; ei < candidates.Count; ei++)
                {
                    if (progressWin.Cancelled)
                    {
                        cancelled = true;
                        break;
                    }

                    if (checker.IsCompletelyInside(candidates[ei]))
                    {
                        if (markedIds.Add(candidates[ei].Id))
                            regionMarked++;
                    }

                    processed++;
                    progressWin.UpdateProgress(processed, totalWork);
                    System.Windows.Forms.Application.DoEvents();
                }

                int skipped = mepElements.Count - candidates.Count;
                regionStats.Add($"封闭区域 {ri + 1}/{regions.Count}：标记 {regionMarked} 个 | 跳过 {skipped} 个无关构件");

                if (cancelled)
                    break;
            }

            stopwatch.Stop();
            progressWin.Close();

            if (cancelled)
            {
                TaskDialog.Show("一键标记封闭区域管线", "操作已取消。");
                return Result.Cancelled;
            }

            // ---- Step 9: 写入参数值 ----
            var toMarkList = mepElements
                .Where(e => markedIds.Contains(e.Id))
                .ToList();

            int marked = 0;
            using (var t = new Transaction(doc, "标记封闭区域管线"))
            {
                t.Start();
                foreach (var elem in toMarkList)
                {
                    Parameter param = elem.LookupParameter(paramName);
                    if (param != null && !param.IsReadOnly)
                    {
                        param.Set(paramValue);
                        marked++;
                    }
                }
                t.Commit();
            }

            // ---- Step 10: 完成提示（含计时和各区域明细） ----
            var elapsed = stopwatch.Elapsed;
            string statsMsg = string.Join("\n", regionStats);
            TaskDialog.Show("一键标记封闭区域管线",
                $"已标记完成，共标记 {marked} 个构件。\n"
                + $"耗时: {elapsed.Minutes}分{elapsed.Seconds}秒\n\n"
                + $"各区域明细:\n{statsMsg}");

            return Result.Succeeded;
        }

        /// <summary>预计算构件的近似包围盒（仅用于空间预过滤，可适度放大）</summary>
        private static (double minX, double minY, double maxX, double maxY) GetApproxBounds(Element elem)
        {
            Location loc = elem.Location;

            if (loc is LocationCurve lc)
            {
                XYZ s = lc.Curve.GetEndPoint(0);
                XYZ e = lc.Curve.GetEndPoint(1);
                double r = ContainmentChecker.GetElementRadius(elem);
                if (r < 0.5) r = 0.5; // 下限保护，避免过小漏筛
                return (
                    Math.Min(s.X, e.X) - r,
                    Math.Min(s.Y, e.Y) - r,
                    Math.Max(s.X, e.X) + r,
                    Math.Max(s.Y, e.Y) + r);
            }

            if (loc is LocationPoint lp)
            {
                BoundingBoxXYZ bb = elem.get_BoundingBox(null);
                if (bb != null)
                    return (bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y);
                return (lp.Point.X, lp.Point.Y, lp.Point.X, lp.Point.Y);
            }

            return (0, 0, 0, 0);
        }

        /// <summary>
        /// 获取文档中所有文字类型的项目参数和共享参数
        /// </summary>
        private static List<string> GetTextParameterNames(Document doc)
        {
            var userParams = new List<string>();
            var systemParams = new List<string>();
            BindingMap map = doc.ParameterBindings;
            var it = map.ForwardIterator();
            it.Reset();
            while (it.MoveNext())
            {
                Definition def = it.Key;
                if (def == null || def.GetDataType() != SpecTypeId.String.Text)
                    continue;

                bool isUserParam = def is ExternalDefinition
                    || (def is InternalDefinition id && id.BuiltInParameter == BuiltInParameter.INVALID);

                if (isUserParam)
                    userParams.Add(def.Name);
                else
                    systemParams.Add(def.Name);
            }
            userParams.Sort();
            systemParams.Sort();
            userParams.AddRange(systemParams);
            return userParams;
        }

        /// <summary>
        /// 收集当前视图内所有机电构件
        /// </summary>
        private static List<Element> CollectMEPElements(Document doc, View view)
        {
            var cats = new List<BuiltInCategory>
            {
                BuiltInCategory.OST_PipeCurves,
                BuiltInCategory.OST_FlexPipeCurves,
                BuiltInCategory.OST_PipeFitting,
                BuiltInCategory.OST_PipeAccessory,
                BuiltInCategory.OST_DuctCurves,
                BuiltInCategory.OST_FlexDuctCurves,
                BuiltInCategory.OST_DuctFitting,
                BuiltInCategory.OST_DuctAccessory,
                BuiltInCategory.OST_CableTray,
                BuiltInCategory.OST_CableTrayFitting,
                BuiltInCategory.OST_MechanicalEquipment,
                BuiltInCategory.OST_ElectricalEquipment,
            };

            var collector = new FilteredElementCollector(doc, view.Id);
            var filter = new ElementMulticategoryFilter(cats);
            return collector.WherePasses(filter)
                .WhereElementIsNotElementType()
                .ToList();
        }
    }

    /// <summary>
    /// 只允许选择 FilledRegion
    /// </summary>
    public class FilledRegionFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem) => elem is FilledRegion;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
