# Gapped / Spaced k-mer 详解
## 一句话概括
**gapped k-mer（间隔 k-mer，也叫 spaced k-mer / spaced seed）**：用一个 0/1 模板从序列中“隔位取样”，取 k 个字符拼成一个特征。连续 k-mer 是它的特例（模板全为 1）。用同样的哈希空间（4^k）换来更长的上下文和更低的命中相关性，从而更抗错配。
---
## 1. 背景：普通 k-mer 及其局限
k-mer 是序列中长度为 k 的**连续**子串，例如 `ACGTTACGAT` 的 5-mer 有 `ACGTT`、`CGTTA`、`GTTAC` 等。它被广泛用于索引、计数、组装、分类和机器学习特征。
连续 k-mer 有两个固有局限：
- **对错配极其敏感**：k 个位置中任何一处替换，整个 k-mer 就变了。
- **信息高度冗余**：相邻 k-mer 共享 k−1 个字符，匹配事件高度相关（文献里叫 **clumping**，即“扎堆”），一个区域里“独立命中机会”其实很少。
## 2. 定义
给定一个二进制模板（mask / pattern / shape）π ∈ {0,1}^w，其中 1 的个数记为 **k（weight 权重）**，w 为 **span（跨度）**。对序列 s 的每个起始位置 i，按 π 中为 1 的位置取字符拼接：
```
g_i = s[i+j₁] s[i+j₂] … s[i+j_k]   （j₁<…<j_k 为 π 中 1 的位置）
```
**例子**：s = `ACGTTACGAT`，π = `11011`（跳过第 3 位），位置 i=0 取 `s0 s1 s3 s4` = **`ACTT`**。
几个要点：
- **weight k 决定哈希空间大小**：|Σ|^k（DNA 为 4^k），与 span 无关。
- **span w 决定上下文长度**：w 越大，捕获的位置依赖越远，但候选放置位置数 L−w+1 越少。
- 连续 k-mer = 模板为 `1…1` 的特例。
**同一数学对象在不同语境下的名字**：
| 语境 | 常用名称 |
|---|---|
| 种子比对 | spaced seed、gapped seed |
| 索引/过滤理论 | gapped q-gram、subset seed |
| 无比对比较 | spaced word |
| 机器学习特征 | gapped k-mer（gkm） |
## 3. 为什么有用：四个动机
### （1）种子敏感性（PatternHunter 的核心洞察）
设两段同源序列的替换率为 p。对**单个**种子在**单个**放置位置，命中概率都是 (1−p)^k，gapped 和连续一样。差别在于**不同放置位置命中事件之间的相关性**：
- 连续 k-mer：相邻放置共享 k−1 个采样位置，命中几乎是“同一事件平移一位”，高度相关 → 有效独立机会远少于名义上的 L−k+1。
- 间隔种子：相邻放置共享的采样位置少得多，命中事件近似独立 → 有效机会 ≈ L−w+1。
净效果：**相同权重下，间隔种子在一个区域里“至少命中一次”的概率更高**。这就是 PatternHunter（Ma, Tromp & Li, 2002）的核心结论：用权重 11、长度 19 的种子（如 `111010010100110101` 这类形状），对 70% 相似度区域的命中率优于 BLAST 的连续 11-mer。后续工作（Keich 等）表明**随机间隔种子已接近最优**，多个种子（PatternHunter II）可进一步逼近上限。
### （2）无丢失种子设计
给定错配模型（如窗口内最多 d 个错配），设计一组种子使**任何**满足条件的比对都保证至少一个种子命中，即覆盖所有错配模式。连续 k-mer 会把区域切碎，某些错配排列能“杀死”所有连续 k-mer；间隔种子中为 0 的位置无所谓是否错配，因此能覆盖更多错配模式。该优化问题一般用 DP / ILP / 贪心近似求解。
### （3）特征与统计角度
- 同样权重 k，gapped k-mer 的 span 更大，**用 4^k 的特征空间捕获 span 级别的长程依赖**（若用连续 l-mer 则需 4^l，如 4^10 ≈ 100 万）。
- 相邻 gapped k-mer 特征之间相关性更低，作为统计特征（D2 类无比对距离、核方法、SVM）信息更“独立”。
- **gkm-SVM**（Ghandi 等，2014）：用 gapped k-mer（如 span 10、weight 6）作特征做调控序列分类，在相同特征预算下优于连续 k-mer。
### （4）过滤与索引效率
- q-gram 过滤理论中，gapped q-gram 在相同权重下过滤更“紧”（Burkhardt & Kärkkäinen）。
- 哈希/草图方法中，间隔取样降低相邻元素的碰撞相关性，减少系统性偏差。
- 生物学上某些位置天然不可靠（测序末端、同聚物、低复杂度），模板可把这些位置设为 0 直接跳过，相当于内置质量掩码。
## 4. 关键性质
- **哈希空间**：|Σ|^k，只取决于权重。
- **模板数量**：长度 w、权重 k 的模板有 C(w,k) 个。
- **反向互补**：DNA 取 canonical 形式时，需同时反转序列和模板（模板 0/1 位置关于中心对称）。
- **多种子**：m 个模板 → 索引大小 ×m，敏感性提升边际递减。
- **注意**：gapped k-mer 命中**不代表**被跳过的碱基匹配——做种子比对这正是想要的；但若用它建图/连边，可能跨重复序列产生假连接，需谨慎处理。
## 5. 设计与选择建议
- **权重 k**：由可接受假阳性（4^k 空间、测序错误率）决定，与连续 k-mer 考虑相同。
- **跨度 w**：w/k 约 1.5–2 倍常是敏感性与实现复杂度的折中；w 越大上下文越远，但每窗口候选放置越少。
- **位置分布**：避免 1 过于聚集（如 `1111000000001111` 接近“连续 + 纯跳过”，效果差）；好的种子通常 1 分布较均匀。
- **多种子 vs 单种子**：预算允许多种子通常优于在单种子上过度优化；随机种子是强基线，可在其上做贪心/DP 微调。
- **自定义掩码**：可把已知不可靠位置设为 0。
## 6. 典型应用
| 场景 | 代表工具/方法 | 用法 |
|---|---|---|
| 同源搜索 | PatternHunter I/II、YASS | 间隔种子做 seed-and-extend |
| megablast | BLAST discontiguous megablast | 长度 18、权重 12 的 discontiguous 模板 |
| 读段比对 | BFAST、SHRiMP 等 | 间隔种子索引 |
| 基因组/宏基因组分类 | CLARK 等 | spaced k-mer 索引，减少近缘物种假阳性 |
| 调控序列/RNA 机器学习 | gkm-SVM、gkm-Explain | gapped k-mer 特征 |
| 无比对系统发育 | Spaced Words / SWAF | 间隔词频率 |
| 组装重叠检测 | 部分 overlap-based 方法 | 间隔种子更敏感地找重叠 |
## 7. 容易混淆的概念
- **Minimizer / syncmer**：选“代表 k-mer”的抽样策略，与是否 gapped **正交**，两者可组合。
- **Kraken2 的 masked k-mer**：指用哈希掩码做 minimizer 选择，**不是** gapped k-mer。
- **Gapped alignment（gapped BLAST）**：比对允许空位，与 gapped k-mer 只是名字像。
- **NLP 的 skip-gram（Word2Vec）**：跳过词做上下文预测，思想类似但场景不同。
- **Subset seed**：每位要求字符属于某子集（如氨基酸类别），gapped 是“全字符 vs 不看”的特例。
## 8. 小例子（Python）
```python
def gapped_kmers(seq, mask):
    idx = [i for i, c in enumerate(mask) if c == "1"]
    return ["".join(seq[i + j] for j in idx)
            for i in range(len(seq) - len(mask) + 1)]
print(gapped_kmers("ACGTTACGAT", "11011"))
# ['ACTT', 'CGTA', 'GTAC', 'TTCG', 'TAGA', 'ACAT']
```
## 9. 参考文献（供深入阅读）
- Ma, Tromp & Li (2002). *PatternHunter: faster and more sensitive homology search.* Bioinformatics.
- Li, Ma 等 (2004). *PatternHunter II: highly sensitive and fast homology search.* GIW.
- Keich, Li & Tromp (2004). *On spaced seeds for similarity search.*（随机种子近似最优）
- Burkhardt & Kärkkäinen (2003). *Better filtering with gapped q-grams.*
- Noé & Kucherov (2005). *YASS: enhancing the sensitivity of DNA similarity search.*（subset seeds）
- Zhang 等 (2000). *A greedy algorithm for aligning DNA sequences.*（discontiguous megablast）
- Ghandi, Lee, Mohammad-Noori & Beer (2014). *Enhanced regulatory sequence prediction using gapped k-mer features.*（gkm-SVM）
- Haubold 等 (2015). Spaced Words / SWAF（无比对比较）。
## 10. 总结
gapped/spaced k-mer = **按 0/1 模板隔位取样的 k 个字符**。核心价值在于：用相同的哈希空间（4^k）换取更长的上下文，并通过**去相关**让种子在含错配区域“至少命中一次”的概率更高、更不扎堆。代价是实现、反向互补和索引管理更复杂。连续 k-mer 只是模板全 1 的特例，因此 gapped k-mer 是对 k-mer 思想的一个自然而强大的推广。