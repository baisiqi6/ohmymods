# 王国 32 PPU 单次多帧像素动画条管线（Pixel Strip Pipeline）

更新：2026-12-27。本规范总结了针对《王国：两位君主》（`32 PPU` 正交侧视）改造的**「灰模引导卡 → 单次 `2×4`/`1×4` 生图 → 无损虚拟网格提取 + 原版色卡锁色 → 轻量逐像素精修」**原创角色/怪物动画生产流程。

> **开源借鉴与边界声明**：虚拟网格子像素相位对齐、3×3 中心核中位数采样、封闭孔洞抠底与诚实步态 QC 的算法思想借鉴自开源项目 [`cayden970207/nb3-pixel-craft`](https://github.com/cayden970207/nb3-pixel-craft)（代码 MIT / 人偶 CC0）。**严禁直接安装或照搬其内置 Q 版日系模板**（54–59px 大头、大眼睛、1px `#000000` 纯黑描边与 8 向等距视角），均与 [美术指导](art-direction.md) 的王国画风基线冲突。本机独立重写的王国特化脚本暂存于 `.local/tools/ktc-pixel-strip/`（不入主仓，待持续复用验证后再决定是否入库）。

---

## 1. 适用场景与核心价值

- **适用**：从零原创或大改**新怪物、新坐骑、新 NPC / 兵种动画**（如后续三界 / 地下地铁线新单位），尤其适合需要全身重心联动（迈步、挥击、扑咬、咆哮）的 4–8 帧动作条。
- **不适用**：已有玩家手绘原稿只需清理杂点的小修（直接基于原稿无损图精修即可）；以及要求 0px 精确机械挂点（如 `GreedHurlerPolicy.Hands` 6 帧掌心坐标）的槽位——这类槽位仍需 Astra 逐像素对齐。
- **核心收益**：把过去“生单帧 → Python 切块旋转硬拼多帧（容易出现皮影戏僵硬感或关节脱臼）”的痛点，改为**一次生图直接输出 8 帧全身联动动画底稿**，再用 1 轮轻量 Astra 逐像素精修收尾即可达到可发版水准。

---

## 2. 王国特化四条硬规则

1. **精确纵横比 1:1 匹配生图分辨率（杜绝缩放拉伸）**
   - 走 Codex 原生 `image_generation`（横图原生 `1536×1024`，`3:2`）时，引导卡务必传 `--aspect 3:2`。例如 `96×72` Boss 2×4 排布经 `--aspect 3:2 --scale 4` 生成精确 **`384×256 @ 4× = 1536×1024`**，每虚拟像素严格对应 `4×4` 真实像素，实测自动提取步距精确命中 `(4.0, 4.0)`、8/8 原始帧未钉底前即全部落在 `y=71`。
2. **双色键防吃色（`green` vs `magenta`）**
   - **贪婪怪 / 含品红或红紫元素的单位**：必须使用 **`--bg green`（`#00FF00`）**。若沿用品红 `#FF00FF` 底，会与贪婪核心/口器色 `#D94369` / `#8E1D37` 串色。
   - **含鲜绿草木 / 迷彩的人类与建筑单位**：使用 **`--bg magenta`（`#FF00FF`）**。
3. **强制原版色板锁色 + 零纯黑描边**
   - 提示词明确写死王国画风（**2–3 级平涂大色块、无 `#000000` 纯黑 1px 外描边、无 Q 版大眼、粗方形可见像素块、无地面阴影**），并在提取时通过 `--palette greed_boss_10` 或 `--palette-from <原版参考图.png>` 严格锁色，配合 `--tidy-orphans` 清除 1px 孤立杂色点。
4. **保底接地，严禁“鸡头锁死”**
   - 保持 `--ground-mode pin-bottom`（落地动作严锁 `y = cell_h - 1`）或 `--ground-mode slot`（跳跃/腾空动作保留原槽位离地相位）；
   - 仅使用躯干核心带整数水平对齐（`--stabilize-x`），**绝不对大体型单位硬贴静止头部**，避免颈肩撕裂。

---

## 3. 本机工具链标准命令（`.local/tools/ktc-pixel-strip/`）

依赖仅需 `python3` + `Pillow` + `numpy`。自测命令：

```bash
python3 -B .local/tools/ktc-pixel-strip/test_ktc_strip.py
```

### Step 1：生成灰模引导卡（预设人偶 或 从旧图集抽轮廓）

```bash
# 方式 A：从已有图集/草稿抽 8 帧生成 3:2 精确 1536x1024 绿底 3 级灰度引导卡
python3 -B .local/tools/ktc-pixel-strip/ktc_strip_guide.py \
  --mode from-atlas --atlas il2cpp/Assets/GreedHurlerAtlas.png \
  --frames 0,2,4,6,8,10,12,14 --cell 96x72 --layout 2x4 \
  --bg green --aspect 3:2 --scale 4 \
  --output /tmp/pilot/walk8_guide.png

# 方式 B：全新单位使用内置侧视灰模预设（human_24px 或 boss_54px）
python3 -B .local/tools/ktc-pixel-strip/ktc_strip_guide.py \
  --mode preset --archetype boss_54px --cycle melee \
  --layout 2x4 --bg green --aspect 3:2 --scale 4 \
  --output /tmp/pilot/melee8_guide.png
```

产物自动配套同名 `.meta.json`（记录 `layout / bg / cell_w / cell_h / grid_w / grid_h / slots`）。

### Step 2：生图（1 张 `ref1` 锚点 + 每动作 1 次单张 `2×4` 生图）

- **单角色锚点 `ref1`（`1:1`）**：输入同世界原版参考图（如原版 Boss 或成年居民）定义 32 PPU 大色块画风与配色，背景锁死 `#00FF00` 或 `#FF00FF`。
- **单次 8 帧动作生图（`1536×1024`）**：`Image 1 = ref1`（角色与画风锁定），`Image 2 = *_guide.png`（精确 2 行 × 4 列姿态、位置与 4×4 虚拟像素格锁定），提示词明确：
  - 按 `Image 2` 的 2×4 精确槽位和每帧全身姿态画出 `Image 1` 的同一角色（亮灰=近侧受光躯干与前臂，暗灰=远侧肢体，中灰=主体）；
  - 严守王国 `32 PPU` 粗方形像素块、2–3 级平涂、**无纯黑描边、无抗锯齿、无模糊、无地面阴影、无网格线与文字**、100% 纯色键底且各帧间留净空。

### Step 3：无损虚拟网格提取、锁色与诚实 QC

```bash
python3 -B .local/tools/ktc-pixel-strip/ktc_extract_strip.py \
  --input /tmp/pilot/walk8_raw.png \
  --meta /tmp/pilot/walk8_guide.meta.json \
  --output /tmp/pilot/walk8_strip.png \
  --palette greed_boss_10 --tidy-orphans --stabilize-x --ground-mode pin-bottom \
  --preview-board /tmp/pilot/walk8_board_4x.png \
  --preview-gif /tmp/pilot/walk8_4x.gif --fps 8 \
  --qc-json /tmp/pilot/walk8_qc.json
```

> 若 AI 生图产生轻微整图比例漂移，追加 `--auto-pitch`（梯度自相关自动反推真实小数步距）并与默认模式对比 `varScore` / `leakPct` 后择优。

### Step 4：1 轮轻量 Astra 逐像素定稿精修

提取产物已满足 8-bit RGBA、二值 Alpha、原版色板、0 色键残留与精确脚线；交付正式包前由 `Codex gpt-6.3-astra` 放大 4× 做 1 轮短平快精修即可：
1. 分离极少数重叠的远近肢体轮廓；
2. 稳定口器/五官与脊顶高光，压低帧间微小像素闪烁；
3. 按游戏逻辑微调命中帧伸展距离与挂点坐标。

---

## 4. 实测基准证据（2026-12-27 · 重置巨臂抛掷怪零手修试点）

使用 Codex `gpt-6.3-astra` 原生 `image_generation` 仅调用 **3 次**（1 张 `ref1` + 1 张 `1536×1024` 8 帧 Walk + 1 张 `1536×1024` 8 帧 Melee，**0 重试、0 手工涂改**），全程约 **5 分钟**，直出过 `ktc_extract_strip.py --palette greed_boss_10` 实测数据如下：

| 指标 | Walk 8 帧直出 | Melee 8 帧直出 | 结论说明 |
|---|---:|---:|---|
| 原始分辨率 / 恢复步距 | `1536×1024` / `(4.0, 4.0)` | `1536×1024` / `(4.0, 4.0)` | `3:2` 精确对齐零拉伸 |
| 强绿键残留 `keyLeakPct` | **`0.0%`** | **`0.0%`** | `#00FF00` 绿底彻底保护品红口器 |
| 色数 / 越界色 / 孤立点 | `10 / 0 / 0` | `10 / 0 / 0` | 100% 锁死原版 Boss 10 色板 |
| 脚线（提取前原始 / 提取后） | 8/8 `y=71` / 8/8 `y=71` | 8/8 `y=71` / 8/8 `y=71` | `floatingFootAlert = false`，0 裁切 |
| 高度范围（`minH/maxH`） | `49–53 px` | `50–53 px` | 与原版 Boss 及现役 `v11.21.1` 尺度一致 |
| 头部帧间变化 `headPixelBoilPct` | `36.25%`（现役 `35.88%`） | `34.06%`（现役 `39.18%`） | 整体稳定，仅齿距与顶光需 1 轮轻量手修 |

**实测结论**：本管线已验证可作为未来全新怪物、坐骑与原创单位的**默认 Gate-1 / Gate-2 底稿生成引擎**（5 分钟直出高质量 8 帧连贯动作，再用 1 轮轻量 Astra 逐像素定稿即可入库）。
