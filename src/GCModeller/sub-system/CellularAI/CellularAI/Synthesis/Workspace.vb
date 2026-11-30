Namespace Synthesis

    ''' <summary>
    ''' 逐基因求解时可复用的<b>线程内</b>缓冲集合：所有热内核都不再分配数组。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 合成内层的调用量级是「基因数 × 每基因数百次二分」，其中每次二分都要
    ''' 排序 400 个 CPM 栅格、做十几次二分查找。旧实现每次调用都 <c>New Single(n)</c> +
    ''' <c>Clone</c> + <c>Array.Sort</c>，几千万次分配既慢又触发 GC。
    ''' </para>
    ''' <para>
    ''' 工作区<b>不是线程安全的</b>：每个并行块／线程各持一个实例。不要跨线程共享。
    ''' </para>
    ''' </remarks>
    Friend NotInheritable Class Workspace

        ''' <summary>细胞数（合成侧）。</summary>
        Public Property CellCount As Integer

        ''' <summary>对照细胞数（列结构侧的谱长度）。</summary>
        Public Property ControlCount As Integer

        ''' <summary>CPM 栅格的保序 Int32 键（升序）与其交换缓冲。</summary>
        Public Property Keys As Integer()
        Public Property KeysTemp As Integer()

        ''' <summary>Int64 键（可为负）与其交换缓冲，用于分位排序。</summary>
        Public Property Keyed As Long()
        Public Property KeyedTemp As Long()

        ''' <summary>带负载的下标缓冲。</summary>
        Public Property Index As Integer()
        Public Property IndexTemp As Integer()

        ''' <summary>计数缓冲（分位取值 / 质量守恒的工作区）。</summary>
        Public Property Counts As Double()

        ''' <summary>最优尝试的备份。</summary>
        Public Property Best As Double()

        ''' <summary>分位锚点与降序名次。</summary>
        Public Property Quantiles As Double()
        Public Property Ordering As Integer()

        ''' <summary>基数排序的桶计数（256）。</summary>
        Public Property Buckets As Integer()

        ''' <summary>质量削平时的"计数降序、并列按下标升序"细胞次序。</summary>
        Public Property SortedCell As Integer()

        ''' <summary>当前基因的对照升序谱（<see cref="Single"/>，float32 栅格）。</summary>
        Public Property Spectrum As Single()

        Public Sub Ensure(nCells As Integer, nControl As Integer)
            If CellCount <> nCells Then
                CellCount = nCells
                Keys = New Integer(nCells - 1) {}
                KeysTemp = New Integer(nCells - 1) {}
                Keyed = New Long(nCells - 1) {}
                KeyedTemp = New Long(nCells - 1) {}
                Index = New Integer(nCells - 1) {}
                IndexTemp = New Integer(nCells - 1) {}
                Counts = New Double(nCells - 1) {}
                Best = New Double(nCells - 1) {}
                Quantiles = New Double(nCells - 1) {}
                Ordering = New Integer(nCells - 1) {}
                SortedCell = New Integer(nCells - 1) {}
            End If

            If ControlCount <> nControl Then
                ControlCount = nControl
                Spectrum = New Single(nControl - 1) {}
            End If

            If Buckets Is Nothing Then
                Buckets = New Integer(255) {}
            End If
        End Sub

    End Class
End Namespace
