# 用 gapped k-mer 生成蛋白质 EC 预测的深度学习输入
## 0. 先给结论
- **能用于 CNN**，而且有三种自然的输入形态；但“哪种形态适合 CNN”取决于表示方式：**逐位置 one-hot 张量 / token 序列最适合 CNN**，**全局计数向量更适合 MLP**（硬塞给 CNN 意义不大）。
- 蛋白质字母表是 20（不是 DNA 的 4），`20^k` 爆炸极快，所以 **k 必须取小（2–3）**，并配合多 mask、降维字母表或哈希。
- 还有一个更优雅的做法：**不预计算 gapped k-mer，而是在卷积核上直接加二进制 mask（spaced/masked convolution）**，让网络自己学“隔位滤波器”。
---
## 1. 蛋白质上 gapped k-mer 的参数约束
| k | 20^k | 说明 |
|---|---|---|
| 2 | 400 | 极便宜，gapped dipeptide |
| 3 | 8,000 | 推荐上限附近，gapped tripeptide |
| 4 | 160,000 | 需哈希/降维字母表，一般不推荐 |
| 5 | 3.2M | 不可行（除非大幅降维） |
- **weight k 取 2–3，span w 取 4–7**；w/k 比 1.5–2.5 常见。
- **多个 mask 拼接**可捕获多种距离（如催化三联体 Ser–His–Asp 的间距模式）；随机 mask 近似最优。
- 经典的 **gapped dipeptide/tripeptide composition**、PseAAC 就是 w 固定的小 k gapped k-mer。
- 蛋白质**不需要**反向互补处理（这点和 DNA 不同）。
- 降维技巧：**reduced alphabet**（如 Murphy 6/10 字母）或 **subset seed**（氨基酸分组）可把 20^k 压到 6^k–10^k。
---
## 2. 三种输入数据生成方案（附代码）
### 方案 A：全局 gapped k-mer 计数向量（gkm-SVM 风格，适合 MLP）
维度 = Σ_masks 20^k，稀疏，长度归一化后与序列长度无关。
```python
import numpy as np
AA = "ACDEFGHIKLMNPQRSTVWY"
IDX = {a: i for i, a in enumerate(AA)}   # X/B/Z 需另行处理
def gapped_count_vector(seq, masks, alpha=20):
    feats = []
    for mask in masks:
        pos = [i for i, c in enumerate(mask) if c == "1"]
        k = len(pos)
        vec = np.zeros(alpha ** k, dtype=np.float32)
        for i in range(max(len(seq) - len(mask) + 1, 0)):
            code, ok = 0, True
            for p in pos:
                a = seq[i + p]
                if a not in IDX:
                    ok = False; break
                code = code * alpha + IDX[a]
            if ok:
                vec[code] += 1
        feats.append(np.log1p(vec / max(len(seq) - len(mask) + 1, 1)))
    return np.concatenate(feats)
# 例：k=3, span=5，选 4 个 mask → 4×8000=32,000 维
feats = gapped_count_vector("ACDEFGHIKLMNPQRSTVWY", ["10101", "11010", "10011", "11100"])
```
- **适用**：MLP、逻辑回归、线性 SVM；作为 CNN 输入时信息已“摊平”，卷积没有序列意义，**不推荐**。
- 常配合 TF-IDF、L2 归一化、feature hashing（2^18 维）使用。
### 方案 B：逐位置 one-hot gapped k-mer 张量（最像 CNN 的用法）
对每个位置 i 输出 `(k, 20)` 的 one-hot；多个 mask 沿通道维拼接。
```python
def gapped_onehot(seq, mask):
    pos = [i for i, c in enumerate(mask) if c == "1"]
    k, w = len(pos), len(mask)
    n = max(len(seq) - w + 1, 0)
    x = np.zeros((n, k, 20), dtype=np.float32)
    for i in range(n):
        for j, p in enumerate(pos):
            a = seq[i + p]
            if a in IDX:
                x[i, j, IDX[a]] = 1.0
    return x          # (L-w+1, k, 20)
```
- 单个 mask：`(L, k, 20)`；m 个 mask 拼成 `(L, m*k, 20)` 或展平 `(L, m*k*20)`。
- **CNN 接法**：
  - `Conv1D`（沿 L，通道 = m·k·20，kernel 3–5）→ 全局池化 → sigmoid（多标签）；
  - 或 `Conv2D`（在 (L, k) 平面上卷，kernel (3,3)）——滤波器可同时跨相邻 gapped k-mer 和跨采样位置。
- **注意**：gapped k-mer 不保留“绝对位置”，但保留了“相对顺序 + 跳位”，这正是 CNN 的局部感受野能利用的。
### 方案 C：哈希 token + embedding（把 gapped k-mer 当“单词”）
把每个 gapped k-mer 编码成 `20^k` 词表中的 ID，得到 token 序列，再用 CNN（或 Transformer）处理。
```python
def gapped_tokens(seq, mask, alpha=20):
    pos = [i for i, c in enumerate(mask) if c == "1"]
    tokens = []
    for i in range(max(len(seq) - len(mask) + 1, 0)):
        code, ok = 0, True
        for p in pos:
            a = seq[i + p]
            if a not in IDX:
                ok = False; break
            code = code * alpha + IDX[a]
        tokens.append(code + 1 if ok else 0)   # 0 = UNK/PAD
    return tokens
```
```python
import torch, torch.nn as nn
class TokenCNN(nn.Module):
    def __init__(self, vocab, dim=64, n_out=1):
        super().__init__()
        self.emb = nn.Embedding(vocab, dim, padding_idx=0)
        self.conv = nn.Sequential(
            nn.Conv1d(dim, 128, 3, padding=1), nn.ReLU(),
            nn.Conv1d(128, 128, 5, padding=2), nn.ReLU(),
        )
        self.fc = nn.Linear(128, n_out)
    def forward(self, ids):            # (B, L)
        x = self.emb(ids).transpose(1, 2)
        x = self.conv(x).max(dim=-1).values
        return self.fc(x)              # sigmoid 后用 BCE
```
- 这就是“文本分类式”的 CNN（类似 Kim-CNN），对多标签 EC 很方便。
- 词表 `20^k+1`：k=3 → 8,001；k=4 → 160,001（可接受但偏大）。
### 方案 D：不预计算特征，用 masked/spaced convolution 把 gapped k-mer 做进网络
输入就是**普通 one-hot 序列** `(L, 20)`，卷积核大小 = span w，但在核上乘一个固定二进制 mask，把 gap 位置的权重置零：
```python
class SpacedConv1d(nn.Module):
    """kernel size = span；二进制 mask 直接实现 gapped k-mer 滤波器"""
    def __init__(self, in_ch, out_ch, mask):
        super().__init__()
        assert len(mask) % 2 == 1          # 建议 w 为奇数，方便对称 padding
        self.w = len(mask)
        self.conv = nn.Conv1d(in_ch, out_ch, self.w, padding=self.w // 2, bias=False)
        self.register_buffer("mask", torch.tensor([float(c) for c in mask]))
    def forward(self, x):                  # (B, 20, L)
        w = self.conv.weight * self.mask.view(1, 1, self.w)
        return nn.functional.conv1d(x, w, padding=self.w // 2)
```
- **这就是“带间隔的卷积”**：每个滤波器只在采样的 k 个位置上有权重，等价于 gapped k-mer 检测器。
- 多 mask → 多分支（每个分支一个 `SpacedConv1d`），再拼接。
- 可把 mask 换成 `sigmoid(gate)` 做**可学习软 mask**，让网络自己决定用哪些位置。
- 与 **dilated conv** 的关系：dilation=2 的 3-tap 卷积就是 mask `10101` 的 gapped k-mer；标准 dilated CNN 本身已能表达规则间隔的 gapped k-mer，显式 gapped 输入/固定 mask 是更强的归纳偏置，在小数据上更有优势。
---
## 3. 数据集与标签（EC 预测专用）
- **数据源**：UniProt **Swiss-Prot（reviewed）**，取 `DE` 行的 `EC=` 注释；剔除 `EC:-`、部分 EC（`1.-.-.-`）、片段。
- **标签**：多标签 + 层次结构（EC 1.1.1.1 共 4 层）；建议**每层单独一组输出头**，或用一个多标签 sigmoid 输出全部层。
- **划分**：用 **MMseqs2/CD-HIT 在 30%–50% 一致性上聚类**，按 cluster 划分 train/val/test，避免同源蛋白泄漏（这是 EC 预测最常见的坑）。
- **残基处理**：`X/B/Z/U/O` 映射到 UNK（索引 20）或直接丢弃含大量 X 的序列；`B/Z` 可近似映射为 D/E、N/Q。
- **长度**：全局计数向量天然长度无关；逐位置张量需 pad/截断 + 全局池化。
- **归一化**：计数向量用 `log1p` 或 TF-IDF；逐位置 one-hot 不需要。
- **类别不平衡**：加权 BCE / focal loss；按层评估 micro/macro F1、AUPR、P@k。
---
## 4. “能否用于 CNN”的明确回答
**可以，但要看表示方式：**
| 输入表示 | 形状 | 推荐网络 | 说明 |
|---|---|---|---|
| 全局 gapped k-mer 计数向量 | (Σ 20^k,) | MLP / 线性模型 | 没有序列轴，CNN 无意义 |
| 逐位置 one-hot gapped k-mer | (L, k, 20) | **Conv1D / Conv2D** | 最自然，CNN 直接卷 |
| gapped k-mer token 序列 | (L,) | **Embedding + CNN** | 文本分类式 |
| 普通 one-hot + masked conv | (L, 20) | **SpacedConv1D** | 把 gapped k-mer 做进卷积核 |
**关键注意点：**
1. **CNN 的局部性是“采样位置上的局部性”**：gapped k-mer 让卷积核跳过 gap，等价于固定 mask 的稀疏卷积；不要期望它“看到”被跳过的碱基。
2. **全局计数向量不要硬 reshape 成“图像”喂 CNN**——通道间没有空间结构，收益很小。
3. **多 mask 拼接**能同时捕获多种间距，是性价比最高的做法；单 mask 也可以，但敏感性提升有限。
4. **小数据时**，显式 gapped k-mer 归纳偏置有帮助；大数据时，预训练蛋白语言模型（ESM/ProtT5）通常更强，gapped k-mer 更适合做**廉价基线或融合特征**。
5. **可学习 mask**（软门控）通常优于手工固定 mask，但需要更多数据。
---
## 5. 推荐起步配置
- **特征**：k=3、span=5，选 4–6 个 mask（如 `10101`、`11010`、`10011`、`11100`、`01110`、`01011`）；或 k=2、span=4（6 个 mask，仅 2,400 维，极便宜）。
- **网络**：`Conv1D(k*20→128, k=3)` → ReLU → `Conv1D(128→128, k=5)` → ReLU → 全局最大池化 → Dropout 0.3 → sigmoid。
- **训练**：Adam 1e-3、batch 64、早停于 val AUPR；多标签 BCE。
- **基线对比**：one-hot CNN（DeepEC 类）、gkm 线性模型、ESM/ProtT5 微调、以及 **gapped k-mer + embedding 融合**。
- **评估**：按 EC 层级报告 micro/macro F1 与 AUPR；用 cluster split；报告随机 split 仅作参考。
---
## 6. 常见坑
- **同源泄漏**：随机划分会严重高估性能，务必按序列一致性聚类划分。
- **标签噪声**：Swiss-Prot 中部分 EC 只到第 3 层；按层过滤或分层评估。
- **多标签**：一个蛋白可能有多个 EC；用 sigmoid + BCE，不要 softmax。
- **X 残基**：直接跳过会导致信息丢失，映射到 UNK 更稳。
- **维度爆炸**：k=4 时多 mask 达到百万级，必须哈希或降维字母表。
- **位置信息丢失**：计数向量不含位置；若催化位点位置重要，用逐位置方案或方案 D。
- **padding**：逐位置张量用 mask 保证 loss 只算有效位置。
---
## 7. 一句话总结
**gapped k-mer 给蛋白质 EC 预测提供的是“隔位取样的短模式”特征：k 取 2–3、配多 mask，可做成计数向量（MLP）、逐位置 one-hot 张量（CNN 最自然）或 token 序列（CNN/Transformer）；CNN 完全可用，最优雅的做法是在卷积核上加二进制 mask（spaced convolution），把 gapped k-mer 直接做进网络结构。**