Imports System

''' <summary>
''' 虚拟细胞工作流的自检入口：按子命令分派到各个 DebugAudit 审计模块。
''' </summary>
''' <remarks>
''' <code>
''' VirtualCellular.test conv     # 流式稀疏矩阵转换
''' VirtualCellular.test sel      # 通用选择器 / 元数据访问（纯内存）
''' VirtualCellular.test meta     # 细胞元数据（缺省用中性列名的 fixture）
''' VirtualCellular.test ctx      # 上下文抽取（选择器 / 分组切片）
''' VirtualCellular.test model    # 模型 Save/Load（v2 全列往返）
''' VirtualCellular.test pert     # 虚拟扰动
''' VirtualCellular.test cells    # 单细胞结果矩阵导出
''' VirtualCellular.test dose     # 剂量（dose）语义与剂量-响应形状
''' VirtualCellular.test traj     # 伪时间轨迹与松弛层不动点
''' </code>
''' 退出码为失败断言数，0 表示全部通过。
''' </remarks>
Public Module Program

    ''' <summary>入口。</summary>
    Public Function Main(args As String()) As Integer
        Dim command As String = If(args Is Nothing OrElse args.Length = 0, "conv", args(0).ToLowerInvariant())

        Select Case command
            Case "conv"
                Return ConverterAudit.Run()
            Case "sel"
                Return SelectionAudit.Run()
            Case "meta"
                Return MetaAudit.Run(If(args.Length > 1, args(1), Nothing))
            Case "model"
                Return ModelAudit.Run(If(args.Length > 1, args(1), Nothing))
            Case "pert"
                Return PerturbAudit.Run(If(args.Length > 1, args(1), Nothing))
            Case "ctx"
                Return ContextAudit.Run()
            Case "cells"
                Return CellBlockAudit.Run()
            Case "dose"
                Return DoseAudit.Run()
            Case "traj"
                Return TrajectoryAudit.Run()
            Case Else
                Call Console.WriteLine("usage: VirtualCellular.test <conv|sel|meta|ctx|model|pert|cells|dose|traj> [path]")
                Return 1
        End Select
    End Function

End Module
