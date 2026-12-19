Imports SMRUCC.Rsharp.Runtime.Interop

<Assembly: RPackageModule>

Public Module zzz

    Sub onLoad()
        Call Vina.Main()
        Call pdbTools.Main()
        Call molecular_tools.Main()
        Call protein_optimizer_tools.Main()
        Call alphafold3.Main()
    End Sub
End Module
