Namespace Synthesis

    ''' <summary>
    ''' 小规模定长数组的<b>稳定</b>基数排序（LSD，8 位一趟），用于替代
    ''' <c>Array.Sort</c> / LINQ <c>OrderBy</c>。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <b>为什么要"稳定"</b>：上游用 <c>OrderBy(key).ThenBy(i)</c> 表达"键相同则按下标升序"。
    ''' 稳定排序 + 按原始下标顺序写入，得到的排列与之逐位相同；而 <c>Array.Sort</c>
    ''' （内省排序）不稳定，会打乱并列项，从而改变"哪些细胞拿到余数"。
    ''' </para>
    ''' <para>
    ''' <b>规模</b>：细胞数只有几百，8 位 × 8 趟 = 8n 次读写，比 <c>n log n</c> 次比较更快，
    ''' 且桶数组（256）在工作区里复用，零分配。
    ''' </para>
    ''' </remarks>
    Friend Module RadixSort

        ''' <summary>
        ''' 对 <paramref name="keys"/> 的前 <paramref name="n"/> 项做按<b>无符号</b>语义的升序稳定排序。
        ''' </summary>
        Public Sub SortInt64(keys As Long(), payload As Integer(), n As Integer,
                             tempKeys As Long(), tempPayload As Integer(), buckets As Integer())
            If n <= 1 Then
                Return
            End If

            Dim srcK As Long() = keys
            Dim dstK As Long() = tempKeys
            Dim srcP As Integer() = payload
            Dim dstP As Integer() = tempPayload

            For shift As Integer = 0 To 56 Step 8
                Call Array.Clear(buckets, 0, 256)

                ' 算术右移 + 掩码：对有符号键也能取出正确的字节（低位不受符号扩展影响）
                For i As Integer = 0 To n - 1
                    Dim slot As Integer = CInt((srcK(i) >> shift) And &HFFL)

                    buckets(slot) += 1
                Next

                Dim offset As Integer = 0

                For b As Integer = 0 To 255
                    Dim size As Integer = buckets(b)

                    buckets(b) = offset
                    offset += size
                Next

                For i As Integer = 0 To n - 1
                    Dim slot As Integer = CInt((srcK(i) >> shift) And &HFFL)
                    Dim at As Integer = buckets(slot)

                    dstK(at) = srcK(i)
                    dstP(at) = srcP(i)
                    buckets(slot) = at + 1
                Next

                Dim swapK As Long() = srcK

                srcK = dstK
                dstK = swapK

                Dim swapP As Integer() = srcP

                srcP = dstP
                dstP = swapP
            Next

            ' 8 趟（偶数）后结果必然回到调用方传入的数组
        End Sub

        ''' <summary>非负 <see cref="Int32"/> 键的升序稳定排序（4 趟）。</summary>
        Public Sub SortInt32(keys As Integer(), n As Integer, temp As Integer(), buckets As Integer())
            If n <= 1 Then
                Return
            End If

            Dim src As Integer() = keys
            Dim dst As Integer() = temp

            For shift As Integer = 0 To 24 Step 8
                Call Array.Clear(buckets, 0, 256)

                For i As Integer = 0 To n - 1
                    Dim slot As Integer = (src(i) >> shift) And 255

                    buckets(slot) += 1
                Next

                Dim offset As Integer = 0

                For b As Integer = 0 To 255
                    Dim size As Integer = buckets(b)

                    buckets(b) = offset
                    offset += size
                Next

                For i As Integer = 0 To n - 1
                    Dim slot As Integer = (src(i) >> shift) And 255
                    Dim at As Integer = buckets(slot)

                    dst(at) = src(i)
                    buckets(slot) = at + 1
                Next

                Dim swap As Integer() = src

                src = dst
                dst = swap
            Next
        End Sub

        ''' <summary>
        ''' <see cref="Double"/> → 可按<b>无符号</b>升序比较的 64 位键
        ''' （IEEE-754 的全序映射：负数整体在前，且同号内保序）。
        ''' </summary>
        Public Function KeyOf(value As Double) As Long
            Dim bits As Long = BitConverter.DoubleToInt64Bits(value)

            If bits < 0L Then
                Return Not bits
            End If

            Return bits Xor Long.MinValue
        End Function

    End Module
End Namespace
