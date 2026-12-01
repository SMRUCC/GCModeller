# ============================================================
# 为 virtualcellular_dose_trajectory_test.R 生成确定性 fixture
#
#   .\make_fixture.ps1
#
# 产出（fixture\ 下）：
#   expression.csv   行 = 基因（G00001..G00300），列 = 细胞（C001..C240）
#                    首列表头必须是 name（load_expr 用表头解析细胞轴）
#   samples.csv      cell / cluster / phase
#                    cluster 用于 group_field + reference + contrast，
#                    phase 只是"额外元数据列"的存在性证明（IDynamicMeta）
#
# 不使用随机数：同一份脚本任何时候都产出同一份矩阵，
# 这样剂量单调性 / 轨迹收敛的断言才有可复现的基准。
# ============================================================

param(
    [string]$Root = "G:\GCModeller\test\virtualcellular\fixture",
    [int]$NGenes = 300,
    [int]$PerCluster = 60,
    [int]$NClusters = 4
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $Root)) {
    New-Item -ItemType Directory -Path $Root -Force | Out-Null
}

$cellIds = @()
$clusterIds = @()
$phaseIds = @()

for ($k = 0; $k -lt $NClusters; $k++) {
    for ($j = 0; $j -lt $PerCluster; $j++) {
        $index = $k * $PerCluster + $j + 1
        $cellIds += ("C{0:D3}" -f $index)
        $clusterIds += ("CL$k")
        $phaseIds += $(if ($k -lt 2) { "early" } else { "late" })
    }
}

$sb = New-Object System.Text.StringBuilder

# 基因 × 细胞矩阵：首列 name
[void]$sb.Append("name,")
[void]$sb.Append(($cellIds -join ","))
[void]$sb.Append("`r`n")

for ($g = 1; $g -le $NGenes; $g++) {
    $base = 6 + ($g % 40)

    [void]$sb.Append(("G{0:D5}" -f $g))

    for ($c = 0; $c -lt $cellIds.Length; $c++) {
        $cluster = [math]::Floor($c / $PerCluster)

        # 前 24 个基因是"标记基因"：随 cluster 指数上升，保证 contrast / 分层签名有结构
        if ($g -le 24) {
            $multiplier = 1.0 + 0.9 * $cluster
        }
        else {
            $multiplier = 1.0 + 0.08 * $cluster
        }

        # 确定性抖动（不用 RNG）：每个细胞对每个基因有一个固定的乘性扰动
        $jitter = 1.0 + 0.4 * [math]::Sin(0.37 * $g + 1.11 * ($c + 1))
        $value = [math]::Floor($base * $multiplier * $jitter) + 1

        [void]$sb.Append(",")
        [void]$sb.Append($value.ToString())
    }

    [void]$sb.Append("`r`n")
}

$exprPath = Join-Path $Root "expression.csv"
[System.IO.File]::WriteAllText($exprPath, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))

$meta = New-Object System.Text.StringBuilder
[void]$meta.Append("cell,cluster,phase`r`n")

for ($c = 0; $c -lt $cellIds.Length; $c++) {
    [void]$meta.Append($cellIds[$c]).Append(",").Append($clusterIds[$c]).Append(",").Append($phaseIds[$c]).Append("`r`n")
}

$metaPath = Join-Path $Root "samples.csv"
[System.IO.File]::WriteAllText($metaPath, $meta.ToString(), (New-Object System.Text.UTF8Encoding($false)))

Write-Host "expression : $exprPath ($((Get-Item $exprPath).Length) bytes)"
Write-Host "samples    : $metaPath ($((Get-Item $metaPath).Length) bytes)"
Write-Host "shape      : $NGenes gene x $($cellIds.Length) cell, $NClusters cluster(s) x $PerCluster cell(s)"
