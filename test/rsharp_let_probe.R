# 探测 R# 常用字符串/路径函数：paste / nchar / file.path
require(GCModeller);

let repo = "K:\\cultral_medium\\metaTraits";

print(paste(repo, "index.json", sep = "\\"));

let p = file.path(repo, "index.json");
print(p);

let n = nchar(repo);
print(n);

print("[PASS] let probe done");
