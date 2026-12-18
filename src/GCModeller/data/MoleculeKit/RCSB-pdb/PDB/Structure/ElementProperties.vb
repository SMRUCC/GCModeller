Namespace Structures

    ''' <summary>
    ''' Physico-chemical properties of a chemical element used by structure rendering.
    ''' </summary>
    Public Class ElementInfo

        Public Property Symbol As String = ""
        Public Property CovalentRadius As Double
        Public Property VdwRadius As Double
        Public Property CpkColor As String = "909090"
        Public Property AtomicMass As Double
        Public Property Valences As Integer() = New Integer() {}

        Public Overrides Function ToString() As String
            Return $"{Symbol} vdw={VdwRadius} cpk={CpkColor}"
        End Function
    End Class

    ''' <summary>
    ''' Element property table for the PDB reader itself.
    ''' </summary>
    ''' <remarks>
    ''' The equivalent table in the SMILES project cannot be referenced here because
    ''' SMILES already depends on RCSB-PDB; importing it would create a circular reference.
    ''' The data below is a local copy of the Jmol/CPK colours and van der Waals radii.
    ''' </remarks>
    Public Module ElementTable

        Private ReadOnly table As Dictionary(Of String, ElementInfo) = buildTable()

        Private Function buildTable() As Dictionary(Of String, ElementInfo)
            Dim data As New Dictionary(Of String, ElementInfo)(StringComparer.OrdinalIgnoreCase)

            Call add(data, "H", 0.31, 1.2, "FFFFFF", 1.008, {1})
            Call add(data, "He", 0.28, 1.4, "D9FFFF", 4.003, {0})
            Call add(data, "Li", 1.28, 1.82, "CC80FF", 6.941, {1})
            Call add(data, "Be", 0.96, 1.53, "C2FF00", 9.012, {2})
            Call add(data, "B", 0.84, 1.92, "FFA0FF", 10.81, {3})
            Call add(data, "C", 0.76, 1.7, "909090", 12.011, {4})
            Call add(data, "N", 0.71, 1.55, "3050F8", 14.007, {3, 5})
            Call add(data, "O", 0.66, 1.52, "FF0D0D", 15.999, {2})
            Call add(data, "F", 0.57, 1.47, "90E050", 18.998, {1})
            Call add(data, "Ne", 0.58, 1.54, "B3E3F5", 20.18, {0})
            Call add(data, "Na", 1.66, 2.27, "AB5CF2", 22.99, {1})
            Call add(data, "Mg", 1.41, 1.73, "8AFF00", 24.305, {2})
            Call add(data, "Al", 1.21, 1.84, "BFA6A6", 26.982, {3})
            Call add(data, "Si", 1.11, 2.1, "F0C8A0", 28.085, {4})
            Call add(data, "P", 1.07, 1.8, "FF8000", 30.974, {3, 5})
            Call add(data, "S", 1.05, 1.8, "FFFF30", 32.06, {2, 4, 6})
            Call add(data, "Cl", 1.02, 1.75, "1FF01F", 35.45, {1, 3, 5, 7})
            Call add(data, "Ar", 1.06, 1.88, "80D1E3", 39.948, {0})
            Call add(data, "K", 2.03, 2.75, "8F40D4", 39.098, {1})
            Call add(data, "Ca", 1.76, 2.31, "3DFF00", 40.078, {2})
            Call add(data, "Sc", 1.7, 2.0, "D6E100", 44.956, {3})
            Call add(data, "Ti", 1.6, 2.0, "BFC2C7", 47.867, {4})
            Call add(data, "V", 1.53, 2.0, "A6A6AB", 50.942, {5})
            Call add(data, "Cr", 1.39, 2.0, "8A99C7", 51.996, {3})
            Call add(data, "Mn", 1.39, 2.0, "9C7AC7", 54.938, {2})
            Call add(data, "Fe", 1.32, 2.0, "E06633", 55.845, {2, 3})
            Call add(data, "Co", 1.26, 2.0, "F090A0", 58.933, {2})
            Call add(data, "Ni", 1.24, 2.0, "50D050", 58.693, {2})
            Call add(data, "Cu", 1.32, 2.0, "C88033", 63.546, {2})
            Call add(data, "Zn", 1.22, 1.39, "7D80B0", 65.38, {2})
            Call add(data, "Ga", 1.22, 1.87, "C28F8F", 69.723, {3})
            Call add(data, "Ge", 1.2, 2.11, "668F8F", 72.63, {4})
            Call add(data, "As", 1.19, 1.85, "BD80E3", 74.922, {3, 5})
            Call add(data, "Se", 1.2, 1.9, "FFA100", 78.971, {2, 4, 6})
            Call add(data, "Br", 1.2, 1.85, "A62929", 79.904, {1, 3, 5})
            Call add(data, "Kr", 1.16, 2.02, "5CB8D1", 83.798, {0})
            Call add(data, "Rb", 2.2, 3.03, "702EB0", 85.468, {1})
            Call add(data, "Sr", 1.95, 2.49, "00FF00", 87.62, {2})
            Call add(data, "Y", 1.9, 2.0, "94FFFF", 88.906, {3})
            Call add(data, "Zr", 1.75, 2.0, "94E0E0", 91.224, {4})
            Call add(data, "Nb", 1.64, 2.0, "73C2C9", 92.906, {5})
            Call add(data, "Mo", 1.54, 2.0, "54B5B5", 95.95, {6})
            Call add(data, "Tc", 1.47, 2.0, "3B9E9E", 98, {7})
            Call add(data, "Ru", 1.41, 2.0, "248F8F", 101.07, {3})
            Call add(data, "Rh", 1.38, 2.0, "0A7D8C", 102.906, {3})
            Call add(data, "Pd", 1.39, 2.0, "006985", 106.42, {2})
            Call add(data, "Ag", 1.45, 2.0, "C0C0C0", 107.868, {1})
            Call add(data, "Cd", 1.44, 2.0, "FFD98F", 112.414, {2})
            Call add(data, "In", 1.42, 2.0, "A67573", 114.818, {3})
            Call add(data, "Sn", 1.39, 2.0, "668080", 118.71, {4})
            Call add(data, "Sb", 1.39, 2.0, "9E63B5", 121.76, {3, 5})
            Call add(data, "Te", 1.38, 2.0, "D47A00", 127.6, {2, 4, 6})
            Call add(data, "I", 1.39, 2.15, "940094", 126.904, {1, 3, 5, 7})
            Call add(data, "Xe", 1.4, 2.4, "429EB0", 131.293, {0})
            Call add(data, "Cs", 2.44, 3.43, "57178F", 132.905, {1})
            Call add(data, "Ba", 2.15, 2.78, "00C900", 137.327, {2})
            Call add(data, "La", 2.07, 2.5, "70D4FF", 138.905, {3})
            Call add(data, "Ce", 2.04, 2.48, "FFFFC7", 140.116, {3, 4})
            Call add(data, "Pr", 2.03, 2.47, "D9FFC7", 140.908, {3})
            Call add(data, "Nd", 2.01, 2.45, "C7FFC7", 144.242, {3})
            Call add(data, "Sm", 2.0, 2.42, "FFC7C7", 150.36, {3})
            Call add(data, "Eu", 1.98, 2.4, "C7FF53", 151.964, {2, 3})
            Call add(data, "Gd", 1.96, 2.38, "FFC753", 157.25, {3})
            Call add(data, "Tb", 1.94, 2.36, "C7C7FF", 158.925, {3})
            Call add(data, "Dy", 1.92, 2.34, "53C7FF", 162.5, {3})
            Call add(data, "Ho", 1.89, 2.32, "A2C7FF", 164.93, {3})
            Call add(data, "Er", 1.87, 2.3, "71C7FF", 167.259, {3})
            Call add(data, "Tm", 1.85, 2.28, "5AC7FF", 168.934, {3})
            Call add(data, "Yb", 1.83, 2.26, "4DC7FF", 173.045, {3})
            Call add(data, "Lu", 1.81, 2.24, "4DB4FF", 174.967, {3})
            Call add(data, "Hf", 1.75, 2.23, "4DA0FF", 178.49, {4})
            Call add(data, "Ta", 1.7, 2.22, "4D8CE6", 180.948, {5})
            Call add(data, "W", 1.62, 2.2, "4D80B3", 183.84, {6})
            Call add(data, "Re", 1.51, 2.2, "4D6FD1", 186.207, {7})
            Call add(data, "Os", 1.44, 2.2, "3AAAE6", 190.23, {4})
            Call add(data, "Ir", 1.41, 2.2, "2296D8", 192.217, {3})
            Call add(data, "Pt", 1.36, 2.13, "D0D0E0", 195.084, {2, 4})
            Call add(data, "Au", 1.36, 1.66, "FFD123", 196.97, {1, 3})
            Call add(data, "Hg", 1.32, 1.55, "B8B8D0", 200.59, {2})
            Call add(data, "Tl", 1.7, 1.96, "A6544D", 204.383, {1, 3})
            Call add(data, "Pb", 1.46, 2.02, "575961", 207.2, {2, 4})
            Call add(data, "Bi", 1.48, 2.07, "9E4FB5", 208.98, {3, 5})

            Return data
        End Function

        Private Sub add(store As Dictionary(Of String, ElementInfo),
                        symbol As String,
                        covalent As Double,
                        vdw As Double,
                        color As String,
                        mass As Double,
                        valences As Integer())

            store(symbol) = New ElementInfo With {
                .Symbol = symbol,
                .CovalentRadius = covalent,
                .VdwRadius = vdw,
                .CpkColor = color,
                .AtomicMass = mass,
                .Valences = valences
            }
        End Sub

        ''' <summary>
        ''' Get the properties of an element symbol (case insensitive).
        ''' </summary>
        Public Function GetElement(symbol As String) As ElementInfo
            If String.IsNullOrWhiteSpace(symbol) Then Return Nothing

            Dim text As String = symbol.Trim()

            If table.ContainsKey(text) Then Return table(text)

            For Each item As ElementInfo In table.Values
                If String.Equals(item.Symbol, text, StringComparison.OrdinalIgnoreCase) Then
                    Return item
                End If
            Next

            Return Nothing
        End Function

        ''' <summary>
        ''' The van der Waals radius in angstrom; 1.7 is used as a neutral fallback.
        ''' </summary>
        Public Function VdwRadius(symbol As String) As Double
            Dim item As ElementInfo = GetElement(symbol)
            Return If(item Is Nothing, 1.7, item.VdwRadius)
        End Function

        ''' <summary>
        ''' The CPK colour as an RRGGBB hex string.
        ''' </summary>
        Public Function CpkColor(symbol As String) As String
            Dim item As ElementInfo = GetElement(symbol)
            Return If(item Is Nothing, "909090", item.CpkColor)
        End Function

        ''' <summary>
        ''' The standard atomic mass.
        ''' </summary>
        Public Function AtomicMass(symbol As String) As Double
            Dim item As ElementInfo = GetElement(symbol)
            Return If(item Is Nothing, 12.011, item.AtomicMass)
        End Function
    End Module
End Namespace
