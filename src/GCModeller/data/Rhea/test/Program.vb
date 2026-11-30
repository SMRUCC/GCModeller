#Region "Microsoft.VisualBasic::72c2ad99d21070a13714485b2bebcece, data\Rhea\test\Program.vb"

    ' Author:
    ' 
    '       asuka (amethyst.asuka@gcmodeller.org)
    '       xie (genetics@smrucc.org)
    '       xieguigang (xie.guigang@live.com)
    ' 
    ' Copyright (c) 2018 GPL3 Licensed
    ' 
    ' 
    ' GNU GENERAL PUBLIC LICENSE (GPL3)
    ' 
    ' 
    ' This program is free software: you can redistribute it and/or modify
    ' it under the terms of the GNU General Public License as published by
    ' the Free Software Foundation, either version 3 of the License, or
    ' (at your option) any later version.
    ' 
    ' This program is distributed in the hope that it will be useful,
    ' but WITHOUT ANY WARRANTY; without even the implied warranty of
    ' MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    ' GNU General Public License for more details.
    ' 
    ' You should have received a copy of the GNU General Public License
    ' along with this program. If not, see <http://www.gnu.org/licenses/>.



    ' /********************************************************************************/

    ' Summaries:


    ' Code Statistics:

    '   Total Lines: 14
    '    Code Lines: 10 (71.43%)
    ' Comment Lines: 0 (0.00%)
    '    - Xml Docs: 0.00%
    ' 
    '   Blank Lines: 4 (28.57%)
    '     File Size: 327 B


    ' Module Program
    ' 
    '     Sub: Main
    ' 
    ' /********************************************************************************/

#End Region

Imports System
Imports System.Linq
Imports SMRUCC.genomics.Data.Rhea

Module Program

    Const test_file = "E:\biodeep\biodeepdb_v3\rhea.rdf"

    ''' <summary>
    ''' 命令行分发：默认运行 BRENDA 解析器自测，<c>rdf</c> 分支保留原有的 Rhea RDF 演示。
    ''' </summary>
    ''' <param name="args">
    ''' <c>brenda [json] [txt] [outdir] [--take=N] [--full]</c> 或 <c>rdf</c>。
    ''' </param>
    ''' <returns>进程退出码。</returns>
    Function Main(args As String()) As Integer
        Dim command As String = If(args IsNot Nothing AndAlso args.Length > 0, args(0).ToLowerInvariant(), "brenda")

        Select Case command
            Case "brenda"
                Return runBrenda(args)
            Case "rdf"
                Dim data As RheaRDF = RheaRDF.Load(test_file)
                Dim reactions = data.GetReactions().ToArray

                Call Console.WriteLine($"loaded {reactions.Length} Rhea reactions")

                Pause()

                Return 0
            Case Else
                Call Console.WriteLine("usage:")
                Call Console.WriteLine("  test brenda [jsonPath] [txtPath] [outputDir] [--take=N] [--full]")
                Call Console.WriteLine("  test rdf")
                Return 2
        End Select
    End Function

    ''' <summary>解析 BRENDA 子命令的参数并运行自测。</summary>
    Private Function runBrenda(args As String()) As Integer
        Dim positional As String() = args.Skip(1).Where(Function(arg) Not arg.StartsWith("--")).ToArray()
        Dim jsonPath As String = If(positional.Length > 0, positional(0), "F:\brenda\brenda_2026_1.json")
        Dim txtPath As String = If(positional.Length > 1, positional(1), "F:\brenda\brenda_2026_1.txt")
        Dim outputDir As String = If(positional.Length > 2, positional(2), Nothing)
        Dim full As Boolean = args.Any(Function(arg) arg.Equals("--full", StringComparison.OrdinalIgnoreCase))
        Dim take As Integer = 20
        Dim takeArg As String = args.FirstOrDefault(Function(arg) arg.StartsWith("--take=", StringComparison.OrdinalIgnoreCase))

        If Not String.IsNullOrEmpty(takeArg) Then
            Dim value As Integer

            If Integer.TryParse(takeArg.Substring("--take=".Length), value) AndAlso value > 0 Then
                take = value
            End If
        End If

        Return BrendaDemo.Run(jsonPath, txtPath, outputDir, take, full)
    End Function
End Module
