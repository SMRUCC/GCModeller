Imports System.Linq
Imports SMRUCC.genomics.Molecule.SMILES
Imports SMRUCC.genomics.Molecule.SMILES.Graph

Namespace Features

    ''' <summary>
    ''' 167 位 MACCS 风格指纹的本地近似实现。
    ''' </summary>
    ''' <remarks>
    ''' Python 版使用 RDKit 的 MACCSkeys；当前 VB.NET 代码库没有 SMARTS 引擎，
    ''' 因此这里基于 MoleculeGraph 的原子/键/环/Morgan 秩实现确定性的 167 位结构键：
    ''' 第 0 位恒为 0（与 RDKit 的 MACCS 位序一致），前 120 位是显式结构规则，
    ''' 后 46 位由 Morgan 秩与 MolKey 哈希得到。它保留位宽与子结构信息，但不保证与 RDKit 位位相同。
    ''' </remarks>
    Public Module MaccsFingerprint

        Public Const Dimension As Integer = 167

        ''' <summary>计算一条 SMILES 的 167 位指纹；解析失败返回全零向量。</summary>
        Public Function Compute(smiles As String) As Double()
            Dim bits As Double() = New Double(Dimension - 1) {}
            Dim graph As MoleculeGraph = Nothing

            If Not MoleculeIO.TryParse(smiles, graph) OrElse graph Is Nothing Then
                Return bits
            End If

            Dim rules As List(Of KeyValuePair(Of String, Func(Of MoleculeGraph, Boolean))) = buildRules()

            For i As Integer = 0 To Math.Min(rules.Count, 120) - 1
                If i + 1 < Dimension AndAlso rules(i).Value(graph) Then
                    bits(i + 1) = 1.0
                End If
            Next

            Dim features As New List(Of String)

            features.AddRange(graph.MorganRanks())
            features.Add(graph.MolKey())

            For Each feature As String In features
                Dim hash As ULong = 2166136261UL

                For Each ch As Char In feature
                    hash = ((hash Xor CULng(AscW(ch))) * 16777619UL) And &HFFFFFFFFUL
                Next

                bits(121 + CInt(hash Mod 46UL)) = 1.0
            Next

            Return bits
        End Function

        ''' <summary>结构键的名称，顺序与位号（1 起）对应。</summary>
        Public Function RuleNames() As String()
            Return buildRules().Select(Function(r) r.Key).ToArray()
        End Function

        Private Function buildRules() As List(Of KeyValuePair(Of String, Func(Of MoleculeGraph, Boolean)))
            Dim rules As New List(Of KeyValuePair(Of String, Func(Of MoleculeGraph, Boolean)))

            Call add(rules, "C>=1", Function(g) countAtoms(g, "C") >= 1)
            Call add(rules, "C>=2", Function(g) countAtoms(g, "C") >= 2)
            Call add(rules, "C>=3", Function(g) countAtoms(g, "C") >= 3)
            Call add(rules, "C>=5", Function(g) countAtoms(g, "C") >= 5)
            Call add(rules, "C>=10", Function(g) countAtoms(g, "C") >= 10)
            Call add(rules, "N>=1", Function(g) countAtoms(g, "N") >= 1)
            Call add(rules, "N>=2", Function(g) countAtoms(g, "N") >= 2)
            Call add(rules, "N>=3", Function(g) countAtoms(g, "N") >= 3)
            Call add(rules, "O>=1", Function(g) countAtoms(g, "O") >= 1)
            Call add(rules, "O>=2", Function(g) countAtoms(g, "O") >= 2)
            Call add(rules, "O>=3", Function(g) countAtoms(g, "O") >= 3)
            Call add(rules, "O>=4", Function(g) countAtoms(g, "O") >= 4)
            Call add(rules, "S>=1", Function(g) countAtoms(g, "S") >= 1)
            Call add(rules, "S>=2", Function(g) countAtoms(g, "S") >= 2)
            Call add(rules, "P>=1", Function(g) countAtoms(g, "P") >= 1)
            Call add(rules, "F>=1", Function(g) countAtoms(g, "F") >= 1)
            Call add(rules, "Cl>=1", Function(g) countAtoms(g, "Cl") >= 1)
            Call add(rules, "Br>=1", Function(g) countAtoms(g, "Br") >= 1)
            Call add(rules, "I>=1", Function(g) countAtoms(g, "I") >= 1)
            Call add(rules, "halogen>=1", Function(g) Halogens(g) >= 1)
            Call add(rules, "halogen>=2", Function(g) Halogens(g) >= 2)
            Call add(rules, "metal>=1", Function(g) countMetals(g) >= 1)
            Call add(rules, "positive charge", Function(g) g.Atoms.Any(Function(a) a.Charge > 0))
            Call add(rules, "negative charge", Function(g) g.Atoms.Any(Function(a) a.Charge < 0))
            Call add(rules, "isotope", Function(g) g.Atoms.Any(Function(a) a.Isotope <> 0))
            Call add(rules, "aromatic atom", Function(g) g.Atoms.Any(Function(a) a.IsAromatic))
            Call add(rules, "aromatic ring", Function(g) g.Rings().Any(Function(r) r.Atoms.Any(Function(i) g.Atoms(i).IsAromatic)))
            Call add(rules, "two aromatic rings", Function(g) countWhere(g.RingSystems(), Function(s) s.Count > 1) > 0)
            Call add(rules, "ring>=1", Function(g) g.Rings().Count >= 1)
            Call add(rules, "ring>=2", Function(g) g.Rings().Count >= 2)
            Call add(rules, "ring>=3", Function(g) g.Rings().Count >= 3)
            Call add(rules, "3-membered ring", Function(g) g.Rings().Any(Function(r) r.Size = 3))
            Call add(rules, "4-membered ring", Function(g) g.Rings().Any(Function(r) r.Size = 4))
            Call add(rules, "5-membered ring", Function(g) g.Rings().Any(Function(r) r.Size = 5))
            Call add(rules, "6-membered ring", Function(g) g.Rings().Any(Function(r) r.Size = 6))
            Call add(rules, "large ring", Function(g) g.Rings().Any(Function(r) r.Size >= 7))
            Call add(rules, "double bond", Function(g) g.Bonds.Any(Function(b) b.order = 2))
            Call add(rules, "triple bond", Function(g) g.Bonds.Any(Function(b) b.order = 3))
            Call add(rules, "aromatic bond", Function(g) g.Bonds.Any(Function(b) b.IsAromatic))
            Call add(rules, "two double bonds", Function(g) countWhere(g.Bonds, Function(b) b.order = 2) >= 2)
            Call add(rules, "carbonyl", Function(g) g.Bonds.Any(Function(b) isCarbonyl(g, b)))
            Call add(rules, "carboxyl", Function(g) g.Bonds.Any(Function(b) isCarbonyl(g, b) AndAlso carbonHasNeighbor(g, b, "O")))
            Call add(rules, "ester", Function(g) g.Bonds.Any(Function(b) isCarbonyl(g, b) AndAlso carbonHasNeighbor(g, b, "O", True)))
            Call add(rules, "amide", Function(g) g.Bonds.Any(Function(b) isCarbonyl(g, b) AndAlso carbonHasNeighbor(g, b, "N")))
            Call add(rules, "aldehyde", Function(g) g.Bonds.Any(Function(b) isCarbonyl(g, b) AndAlso g.TotalH(carbonOf(g, b)) = 1))
            Call add(rules, "hydroxyl", Function(g) g.Atoms.Any(Function(a) a.Element = "O" AndAlso g.TotalH(g.Atoms.IndexOf(a)) > 0))
            Call add(rules, "phenol", Function(g) g.Atoms.Any(Function(a) a.Element = "O" AndAlso aromaticNeighbor(g, g.Atoms.IndexOf(a))))
            Call add(rules, "alcohol", Function(g) g.Atoms.Any(Function(a) a.Element = "O" AndAlso aliphaticNeighbor(g, g.Atoms.IndexOf(a))))
            Call add(rules, "ether", Function(g) bridgingAtom(g, "O", 2))
            Call add(rules, "amine N-H", Function(g) g.Atoms.Any(Function(a) a.Element = "N" AndAlso g.TotalH(g.Atoms.IndexOf(a)) > 0))
            Call add(rules, "primary amine", Function(g) g.Atoms.Any(Function(a) a.Element = "N" AndAlso g.TotalH(g.Atoms.IndexOf(a)) >= 2))
            Call add(rules, "secondary amine", Function(g) g.Atoms.Any(Function(a) a.Element = "N" AndAlso g.TotalH(g.Atoms.IndexOf(a)) = 1))
            Call add(rules, "tertiary amine", Function(g) g.Atoms.Any(Function(a) a.Element = "N" AndAlso g.TotalH(g.Atoms.IndexOf(a)) = 0))
            Call add(rules, "nitrile", Function(g) g.Bonds.Any(Function(b) b.order = 3 AndAlso (g.Atoms(b.a).Element = "N" OrElse g.Atoms(b.b).Element = "N")))
            Call add(rules, "nitro", Function(g) g.Atoms.Any(Function(a) a.Element = "N" AndAlso countWhere(g.BondsOf(g.Atoms.IndexOf(a)), Function(b) b.order = 2) >= 2))
            Call add(rules, "sulfone", Function(g) g.Atoms.Any(Function(a) a.Element = "S" AndAlso countWhere(g.BondsOf(g.Atoms.IndexOf(a)), Function(b) b.order = 2) >= 2))
            Call add(rules, "sulfoxide", Function(g) g.Atoms.Any(Function(a) a.Element = "S" AndAlso countWhere(g.BondsOf(g.Atoms.IndexOf(a)), Function(b) b.order = 2) = 1))
            Call add(rules, "thiol", Function(g) g.Atoms.Any(Function(a) a.Element = "S" AndAlso g.TotalH(g.Atoms.IndexOf(a)) > 0))
            Call add(rules, "phosphate", Function(g) g.Atoms.Any(Function(a) a.Element = "P" AndAlso countAtoms(g, "O") >= 4))
            Call add(rules, "quaternary ammonium", Function(g) g.Atoms.Any(Function(a) a.Element = "N" AndAlso a.Charge > 0))
            Call add(rules, "cation", Function(g) g.Atoms.Any(Function(a) a.Charge > 0))
            Call add(rules, "anion", Function(g) g.Atoms.Any(Function(a) a.Charge < 0))
            Call add(rules, "chiral center", Function(g) g.Atoms.Any(Function(a) a.Stereo <> AtomStereo.None))
            Call add(rules, "double bond stereo", Function(g) g.Bonds.Any(Function(b) b.Stereo <> BondStereo.None))
            Call add(rules, "heterocycle N", Function(g) heteroRing(g, "N"))
            Call add(rules, "heterocycle O", Function(g) heteroRing(g, "O"))
            Call add(rules, "heterocycle S", Function(g) heteroRing(g, "S"))
            Call add(rules, "aromatic N", Function(g) g.Atoms.Any(Function(a) a.Element = "N" AndAlso a.IsAromatic))
            Call add(rules, "aromatic O", Function(g) g.Atoms.Any(Function(a) a.Element = "O" AndAlso a.IsAromatic))
            Call add(rules, "aromatic S", Function(g) g.Atoms.Any(Function(a) a.Element = "S" AndAlso a.IsAromatic))
            Call add(rules, "degree>=4 atom", Function(g) g.Atoms.Any(Function(a) g.Degree(g.Atoms.IndexOf(a)) >= 4))
            Call add(rules, "sp3 carbon", Function(g) g.Atoms.Any(Function(a) a.Element = "C" AndAlso g.Hybridization(g.Atoms.IndexOf(a)) = Hybridization.SP3))
            Call add(rules, "sp2 carbon", Function(g) g.Atoms.Any(Function(a) a.Element = "C" AndAlso g.Hybridization(g.Atoms.IndexOf(a)) = Hybridization.SP2))
            Call add(rules, "branched carbon", Function(g) g.Atoms.Any(Function(a) a.Element = "C" AndAlso g.Degree(g.Atoms.IndexOf(a)) > 2))
            Call add(rules, "methyl", Function(g) g.Atoms.Any(Function(a) a.Element = "C" AndAlso g.TotalH(g.Atoms.IndexOf(a)) = 3))
            Call add(rules, "methylene", Function(g) g.Atoms.Any(Function(a) a.Element = "C" AndAlso g.TotalH(g.Atoms.IndexOf(a)) = 2))
            Call add(rules, "methine", Function(g) g.Atoms.Any(Function(a) a.Element = "C" AndAlso g.TotalH(g.Atoms.IndexOf(a)) = 1))
            Call add(rules, "two methyl", Function(g) countWhere(g.Atoms, Function(a) a.Element = "C" AndAlso g.TotalH(g.Atoms.IndexOf(a)) = 3) >= 2)
            Call add(rules, "two NH2", Function(g) countWhere(g.Atoms, Function(a) a.Element = "N" AndAlso g.TotalH(g.Atoms.IndexOf(a)) >= 2) >= 2)
            Call add(rules, "two OH", Function(g) countWhere(g.Atoms, Function(a) a.Element = "O" AndAlso g.TotalH(g.Atoms.IndexOf(a)) > 0) >= 2)
            Call add(rules, "N in aromatic ring", Function(g) heteroRing(g, "N") AndAlso g.Atoms.Any(Function(a) a.Element = "N" AndAlso a.IsAromatic))
            Call add(rules, "fused rings", Function(g) g.RingSystems().Any(Function(s) s.Count > 1))
            Call add(rules, "acyclic", Function(g) g.Rings().Count = 0)
            Call add(rules, "single component", Function(g) g.Atoms.Count > 0)

            For Each element As String In New String() {
                "H", "Li", "B", "Na", "Mg", "Al", "Si", "P", "S", "Cl", "K", "Ca", "Ti", "Fe", "Co", "Ni",
                "Cu", "Zn", "Se", "Br", "Ag", "Sn", "I", "Ba", "Pt", "Au", "Hg", "Pb", "Mn", "Cr", "Mo",
                "Cd", "As", "Sb", "Bi", "B"
            }
                Dim target As String = element
                Call add(rules, element & ">=1", Function(g) countAtoms(g, target) >= 1)
            Next

            Return rules
        End Function

        Private Sub add(rules As List(Of KeyValuePair(Of String, Func(Of MoleculeGraph, Boolean))),
                        name As String,
                        rule As Func(Of MoleculeGraph, Boolean))
            If rules.Count < 120 Then
                rules.Add(New KeyValuePair(Of String, Func(Of MoleculeGraph, Boolean))(name, rule))
            End If
        End Sub

        Private Function countAtoms(graph As MoleculeGraph, element As String) As Integer
            Return countWhere(graph.Atoms, Function(a) String.Equals(a.Element, element, StringComparison.OrdinalIgnoreCase))
        End Function

        Private Function countWhere(Of T)(source As IEnumerable(Of T), predicate As Func(Of T, Boolean)) As Integer
            Return Enumerable.Count(source, predicate)
        End Function

        Private Function Halogens(graph As MoleculeGraph) As Integer
            Return countAtoms(graph, "F") + countAtoms(graph, "Cl") + countAtoms(graph, "Br") + countAtoms(graph, "I")
        End Function

        Private Function countMetals(graph As MoleculeGraph) As Integer
            Dim metalSet As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
                "Li", "Na", "K", "Mg", "Ca", "Al", "Fe", "Co", "Ni", "Cu", "Zn", "Ag", "Sn", "Ba", "Pt", "Au", "Hg", "Pb", "Mn", "Cr", "Mo", "Cd"
            }

            Return countWhere(graph.Atoms, Function(a) metalSet.Contains(a.Element))
        End Function

        Private Function carbonOf(graph As MoleculeGraph, bond As Bond) As Integer
            Return If(graph.Atoms(bond.a).Element = "C", bond.a, bond.b)
        End Function

        Private Function isCarbonyl(graph As MoleculeGraph, bond As Bond) As Boolean
            If bond.order <> 2 OrElse graph.Atoms(bond.a).Element <> "C" AndAlso graph.Atoms(bond.b).Element <> "C" Then
                Return False
            End If

            Return graph.Atoms(bond.a).Element = "O" OrElse graph.Atoms(bond.b).Element = "O"
        End Function

        Private Function carbonHasNeighbor(graph As MoleculeGraph, bond As Bond, element As String,
                                           Optional requireCarbon As Boolean = False) As Boolean
            Dim carbon As Integer = carbonOf(graph, bond)

            For Each item As (neighbor As Integer, order As Double) In graph.Neighbors(carbon)
                Dim atom As Atom = graph.Atoms(item.neighbor)

                If atom.Element <> element Then Continue For

                If requireCarbon AndAlso Not graph.Neighbors(item.neighbor).Any(Function(n) graph.Atoms(n.neighbor).Element = "C") Then
                    Continue For
                End If

                Return True
            Next

            Return False
        End Function

        Private Function aromaticNeighbor(graph As MoleculeGraph, index As Integer) As Boolean
            Return graph.Neighbors(index).Any(Function(n) graph.Atoms(n.neighbor).IsAromatic)
        End Function

        Private Function aliphaticNeighbor(graph As MoleculeGraph, index As Integer) As Boolean
            Return graph.Neighbors(index).Any(Function(n) Not graph.Atoms(n.neighbor).IsAromatic)
        End Function

        Private Function bridgingAtom(graph As MoleculeGraph, element As String, minimumDegree As Integer) As Boolean
            Return graph.Atoms.Any(Function(a) a.Element = element AndAlso
                                            graph.Degree(graph.Atoms.IndexOf(a)) >= minimumDegree)
        End Function

        Private Function heteroRing(graph As MoleculeGraph, element As String) As Boolean
            Return graph.Rings().Any(Function(r) r.Atoms.Any(Function(i) graph.Atoms(i).Element = element))
        End Function

    End Module

End Namespace
