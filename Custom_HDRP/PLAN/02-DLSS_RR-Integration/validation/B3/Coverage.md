# B3 透明 / 粒子 / SSS / Forward 覆盖验收状态（任务 T9 / evidence V9）

**判定：PARTIAL（Classic/隔离诊断与拒绝负例齐全；缺 RR-active 覆盖与 item 5 贡献 mask）。** 基线 `1109b3b`，2026-12-27；本轮 B2 单会话三路真实采集已完成（见 [ThreeWayAndItem5.md](ThreeWayAndItem5.md)），但未导出透明/粒子贡献 mask，item 5 仍 PARTIAL。

| 项目 | 判定 | 证据 | 缺口 |
|---|---|---|---|
| 透明/粒子 Classic 混合与 Guide 诊断 | PASS（Classic 诊断范围） | [validation/evidence/V9/Run-01/Transparency01–05.xml](../evidence/V9/Run-01/Transparency01.xml)；[G8-GuideContract.md](../B2/WP-G/G8-GuideContract.md#透明玻璃和粒子混合诊断w2a)；[Contribution02](file:///E:/DLSSRR-Evidence/B2-SponzaChain01/ColorNoTransparency01/Contribution02/Verified.txt) | 仅 Classic、无真实 RR 消费；无 RR/Noisy 同帧贡献 mask |
| Sponza 透明几何与 AlphaTest | PASS（组级、静态、零 evaluate） | [C5SponzaTransparencyGeometry01.xml](../B2/WP-G/C5SponzaTransparencyGeometry01.xml#L23)（4 个透明挂链槽组级 4 像素、深度/MV 逐位不变）；[C5SponzaAlphaTest01.xml](../B2/WP-G/C5SponzaAlphaTest01.xml)（192 Ivy + 37 Vase 像素） | 不按槽分摊、单镜位不覆盖全部 23 AlphaTest 槽/全部透明槽；无 RR-active |
| 不支持的透明/折射/特殊内容 fail-closed | PASS（预检拒绝范围） | 动态折射拒绝（B2 RunSummary「Dynamic HDRP refraction rejected before RR bypass — 2026-12-25」）；Decal / Custom Pass / StackLit 拒绝与覆盖负例；[B6-Audit.md](../B2/WP-B/B6-Audit.md) SSGI 整相机 Classic 回退 | 需在 B3 验收链中确认 `ActiveMode=Off` + 经典路径恢复与两条 fallback；当前为隔离/零调用 |
| Forward / 特殊材质 Guide | PARTIAL | 标准 Forward Lit 同帧 `scheduled=0xCD`、2,700 表面 + 16,500 天空；Forward 动态材质门；受限 StackLit ForwardOnly 诊断 [V5/Run-01](../evidence/V5/Run-01/Summary.md)；Opaque Alpha Cutout [V5/Run-02](../evidence/V5/Run-02/Fixed01.xml) | 通用 ForwardOnly/StackLit/LayeredLit 等生产混合与 active RR 支持未签收；G2/G8 仍拒绝不支持类别 |
| SSS Guide 与皮肤 | PARTIAL | [G8-GuideContract.md](../B2/WP-G/G8-GuideContract.md#sponza-screen-space-sss-formula-and-omission) C-RT-10 同帧公式与关闭省略；生产 `C5SponzaAlphaTest01` 等 | 无皮肤 SSS 场景 C-VAL-01 item 2 判定；Sponza 签收 Profile 为 RTSSS 关；无 RR-active SSS 画面 |
| C-VAL-01 item 5 贡献 mask | PARTIAL / 不能判定 PASS | 见 [ThreeWayAndItem5.md](ThreeWayAndItem5.md)：Classic mask 方法 + `Measure-CVal01.py coverage` 离线 16/16；本轮 B2 会话只采最终 LDR/FP16 输出，未导出 RR/Noisy mask | 缺同一次采集/同判定/同 ROI 的 RR 与 Noisy mask（及固定透明/粒子探针场景），无法计算面积差与保留率 |

结论：T9 记 **PARTIAL**。按 C-COV-01/B3 门槛，代表性透明/粒子与 Forward 材质必须要么在 `RRGuideCoverageReport=Supported` 时通过同帧 Guide/ColorBeforeTransparency 验证，要么在 coverage preflight 被归类 unsupported 且验证该相机 `ActiveMode=Off` + 经典路径；不得把带错误 Guide 的 RR-active capture 计为已支持。未知内容默认 unsupported。
