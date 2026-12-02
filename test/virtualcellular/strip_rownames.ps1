# ============================================================
# 去掉 R# write.csv 写在首列的 "[i, ]" 行名
#
#   .\strip_rownames.ps1 -Root "K:\hsa\20261201\result\full30409\dose_traj"
#
# R# 的 write.csv 默认 row_names = TRUE，会把行号写成一个带逗号的引号字段
# （"[12, ]"），普通 CSV 里就变成一列无意义的列。脚本已改成 row_names = FALSE，
# 这个工具用于把**已经生成**的历史产物就地修正（先写 .tmp 再替换，可复核行数）。
# ============================================================

param(
    [Parameter(Mandatory = $true)]
    [string]$Root
)

$ErrorActionPreference = "Stop"

$files = @(Get-ChildItem -Path $Root -Filter "*.csv" -Recurse -File)

foreach ($f in $files) {
    $lines = [System.IO.File]::ReadAllLines($f.FullName)
    $n = $lines.Length

    if ($n -eq 0) {
        Write-Host "skip (empty): $($f.Name)"
        continue
    }

    $first = $lines[0]

    if (-not ($first.StartsWith(",") -or $first.StartsWith('"'))) {
        Write-Host "skip (already clean): $($f.FullName)"
        continue
    }

    $sb = New-Object System.Text.StringBuilder ($n * 64)

    for ($i = 0; $i -lt $n; $i++) {
        $l = $lines[$i]

        if ($l.StartsWith('"')) {
            $q = $l.IndexOf('"', 1)

            if (($q -ge 1) -and ($q + 1 -lt $l.Length) -and ($l[$q + 1] -eq ',')) {
                $l = $l.Substring($q + 2)
            }
        }
        elseif ($l.StartsWith(",")) {
            $l = $l.Substring(1)
        }

        [void]$sb.Append($l)
        [void]$sb.Append("`r`n")
    }

    $temp = $f.FullName + ".tmp"
    [System.IO.File]::WriteAllText($temp, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))

    # 复核：行数不变、首行不再以引号/逗号开头
    $check = [System.IO.File]::ReadAllLines($temp)

    if ($check.Length -ne $n) {
        throw "line count changed for $($f.Name): $($check.Length) vs $n"
    }
    if ($check[0].StartsWith('"') -or $check[0].StartsWith(",")) {
        throw "header still carries a row name column: $($f.Name)"
    }

    [System.IO.File]::Delete($f.FullName)
    [System.IO.File]::Move($temp, $f.FullName)

    Write-Host ("stripped {0,3} row(s): {1}" -f ($n - 1), $f.FullName)
}

Write-Host "done"
