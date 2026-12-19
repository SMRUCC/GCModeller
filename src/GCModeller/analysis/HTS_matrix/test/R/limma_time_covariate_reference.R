#!/usr/bin/env Rscript
#
# limma_time_covariate_reference.R
#
# 为 HTS_matrix 的时间协变量 limma 计算模块生成 GNU R (limma) 金标准结果：
#
#   logX <- per-gene log2 scale transform
#   design <- model.matrix(~ group + time)
#   fit <- limma::lmFit(logX, design)
#   fit <- limma::eBayes(fit)
#   topTable(fit, coef = "grouptreat", number = Inf, sort.by = "none")
#
# 用法:
#   Rscript limma_time_covariate_reference.R <inputDir> <outputDir>
#
# <inputDir> 需要包含:
#   counts.csv    genes x samples 的原始 counts 矩阵（第一列是基因 id，第一行是样本 id）
#   metadata.csv  三列: sample,group,time（group 为 control / treat，time 为数值时间）
#
# 输出（<outputDir>）:
#   limma_time.csv       logFC, AveExpr, t, P.Value, adj.P.Val, B
#   limma_time_diag.txt  s2_prior / df_prior / df_total / var_prior / stdev_unscaled

args <- commandArgs(trailingOnly = TRUE)

if (length(args) < 2) {
    stop("usage: Rscript limma_time_covariate_reference.R <inputDir> <outputDir>")
}

inputDir <- args[1]
outputDir <- args[2]

dir.create(outputDir, showWarnings = FALSE, recursive = TRUE)

suppressPackageStartupMessages(library(limma))

counts <- as.matrix(read.csv(file.path(inputDir, "counts.csv"), row.names = 1, check.names = FALSE))
storage.mode(counts) <- "double"

meta <- read.csv(file.path(inputDir, "metadata.csv"), stringsAsFactors = FALSE)
groups <- meta$group[match(colnames(counts), meta$sample)]
times <- meta$time[match(colnames(counts), meta$sample)]

if (any(is.na(groups)) || any(is.na(times))) {
    stop("metadata.csv does not contain group and time for every sample of counts.csv")
}

logScale2 <- function(v) {
    positive <- v[v > 0]
    if (length(positive) == 0) {
        return(rep(0, length(v)))
    }
    minValue <- min(positive)
    ifelse(v <= 0, 0, log2(v + 1 - minValue))
}

logX <- t(apply(counts, 1, logScale2))
dimnames(logX) <- dimnames(counts)

group <- factor(groups, levels = c("control", "treat"))
design <- model.matrix(~ group + times)
colnames(design) <- c("(Intercept)", "grouptreat", "time")

fit <- limma::lmFit(logX, design)
fit <- limma::eBayes(fit)

coefName <- "grouptreat"
table <- limma::topTable(fit, coef = coefName, number = Inf, sort.by = "none")
write.csv(as.matrix(table[, c("logFC", "AveExpr", "t", "P.Value", "adj.P.Val", "B")]),
          file.path(outputDir, "limma_time.csv"), quote = FALSE)

diagnostics <- c(
    s2_prior = fit$s2.prior,
    df_prior = as.numeric(fit$df.prior)[1],
    df_total = as.numeric(fit$df.total)[1],
    var_prior = as.numeric(fit$var.prior)[1],
    stdev_unscaled = unname(fit$stdev.unscaled[coefName, 1])
)

writeLines(sprintf("%s=%.17g", names(diagnostics), diagnostics), file.path(outputDir, "limma_time_diag.txt"))

cat("time covariate reference generation done\n")
