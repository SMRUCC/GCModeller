# GCModeller <a href="https://gcmodeller.org"><img src="assets/logo.png" width="150" align="right" alt="GCModeller logo"></a>

**Genomics CAD (Computer Assistant Design) Modeller System**

[![License: GPL-3.0-or-later](https://img.shields.io/badge/License-GPL--3.0--or--later-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/)
[![NuGet: sciBASIC feed](https://img.shields.io/badge/NuGet-sciBASIC%20feed-004880.svg)](https://nuget.scibasic.net/tags.html?tag=gcmodeller)
[![DOI](https://zenodo.org/badge/48901128.svg)](https://zenodo.org/badge/latestdoi/48901128)

GCModeller is a .NET / R# workbench for systems biology and synthetic biology. It combines reusable bioinformatics algorithms, omics-analysis workflows, biological data models, network and metabolic modelling tools, and molecular modelling utilities. The core implementation is written primarily in VB.NET and is exposed to R# scripts through dedicated API packages. GCModeller is developed on the sciBASIC.NET framework, and its compiled `SMRUCC.genomics.*` DLL libraries are distributed as NuGet packages through the sciBASIC NuGet server.

The codebase is organized around three complementary layers:

- **Algorithm and model core** (`src/GCModeller/`) for sequence analysis, functional genomics, systems analysis, biological data I/O, and visualization.
- **R# scripting interface** (`src/workbench/R#/`) that exposes the core libraries as importable R# modules.
- **Optional tool integrations** (`src/interops/`) for workflows that call external bioinformatics programs such as BLAST+, DIAMOND, MEME Suite, Circos, Cytoscape, and PHYLIP.

GCModeller is research software under active development. Component maturity varies, and some workflows require external tools, model weights, reference databases, or optional R/Bioconductor packages that are not distributed in this repository.

## Repository layout

| Path | Purpose |
|---|---|
| `src/GCModeller/` | Public core algorithm and model projects; key areas include `core`, `data`, `analysis`, `annotations`, `models`, `sub-system`, `visualize`, `CLI_tools`, and `foundation`. |
| `src/interops/` | Adapters and data parsers for external tools (`localblast`, `meme_suite`, `RNA-Seq`, and `visualize`). |
| `src/workbench/R#/` | R# API kits that expose core functionality through `imports` modules. |
| `src/R-sharp/` | R# language host and runtime (Git submodule). |
| `src/runtime/` | Shared runtime and supporting third-party submodules. These are general runtime dependencies rather than the biological algorithm implementations. |
| `src/repository/` | Repository and database client projects used by some data services. |
| `test/`, `test/demo/` | R# API tests, example scripts, fixtures, and generated reports. |
| `R/`, `man/`, `vignettes/`, `DESCRIPTION`, `NAMESPACE` | R# package wrapper, generated reference documentation, and package metadata. |

## Core capabilities

The following sections summarize selected public components. Paths are relative to `src/GCModeller/` unless noted otherwise.

### Sequence analysis and genome annotation

- **Alignment, clustering, and homology search** (`analysis/SequenceToolkit/`): managed multiple-sequence alignment components (including Clustal Omega-style progressive alignment), DIAMOND-style protein search and MiniBlast, CD-HIT-style clustering, Smith-Waterman/BLOSUM scoring, and sequence-tool command-line utilities.
- **Profile HMM and motif analysis** (`analysis/SequenceToolkit/Pfam-HMM/`, `MotifFinder/`, `MotifScanner/`, `SequenceLogo/`, `SequencePatterns/`): HMMER/Pfam domain annotation, Gibbs/EM-style de novo motif discovery, PWM and pattern scanning, sequence logos, motif graphs, and virtual footprint models.
- **CRISPR, primers, and regulatory sites** (`analysis/Motifs/CRISPR/`, `analysis/Motifs/PrimerDesigner/`, `analysis/Motifs/VirtualFootprint/`): CRISPR-locus detection, sgRNA helper workflows, primer and restriction-site utilities, and transcription-factor binding-site models.
- **Gene and transcript annotation** (`analysis/RNA-Seq/TSSAR/`, `annotations/Bifrost/Prodigal/`, `annotations/Bifrost/MetaEuk/`): TSS/UTR annotation for dRNA-seq data and managed prokaryotic/eukaryotic gene-calling components.

### Comparative genomics and functional enrichment

- **Comparative genome analysis** (`analysis/SequenceToolkit/DNA_Comparative/`, `gwANI/`, `SNP/`, `ClusterMatrix/`, `analysis/OperonMapper/`): genome-signature calculations, genome-wide ANI, SNP extraction and annotation, homology matrices, and operon prediction.
- **Functional enrichment and co-expression** (`annotations/GSEA/`, `annotations/GO/`, `annotations/KEGG/`, `annotations/WGCNA/`): GSEA, GSVA/ssGSEA-style scoring, multi-omics GSVA, PFSNet subnetwork enrichment, FELLA diffusion/PageRank enrichment, GO and KEGG enrichment, and WGCNA module analysis.
- **Gene-protein-reaction associations** (`annotations/GPR/`): gene-to-metabolic-reaction association scoring using co-expression, conserved synteny, operon context, enzyme-complex evidence, and reaction continuity.

### Omics and systems analysis

- **Transcriptomics, proteomics, and multi-omics** (`analysis/RNA-Seq/`, `analysis/Microarray/`, `analysis/HTS_matrix/`, `annotations/Proteomics/`): expression-matrix construction and normalization, differential-expression utilities, label-free and iTRAQ proteomics summaries, sparse single-cell count statistics, and multi-omics integration helpers.
- **Metagenomics and phenotype models** (`analysis/Metagenome/`, `analysis/metaTraits/`): De Bruijn assembly helpers, contig/MAG binning, diversity metrics (including UniFrac-style measures), k-mer classification, functional annotation including PICRUSt-style KO prediction and CARD/VFDB references, and ensemble trait models.
- **Metabolic and dynamical modelling** (`sub-system/FBA/`, `sub-system/PLAS.NET/`, `sub-system/Metaboliq/`): flux balance analysis with linear-programming solvers, S-system/SGrid dynamics and topology exploration, and metabolic time-series models using structured liquid networks.

### Regulatory networks and cellular modelling

- **Network construction and inference** (`models/Networks/`, `sub-system/BNLearn/`, `sub-system/GeneTree/`, `sub-system/GEARS/`, `sub-system/GPS/`, `sub-system/SpikingLoop/`): ARACNE/DPI mutual-information networks, elastic-net and partial-correlation methods, Bayesian and dynamic Bayesian networks, XGBoost gene-regulatory models, graph-neural and graph-transformer perturbation models, and spiking-network models.
- **Phenotype and regulatory-dynamics models** (`sub-system/CellPhenotype/`, `sub-system/FuzzyGene/`): links between co-expression/GRN evidence and metabolic phenotype models, plus neuro-fuzzy gene-regulatory models with steady-state and perturbation solvers.
- **Single-cell perturbation models** (`sub-system/CellularAI/`, `sub-system/Squiiff/`): perturbation-response synthesis, conditional diffusion autoencoders, and sparse single-cell count utilities.

### Molecular modelling and design

- **Structure prediction and molecular structure utilities** (`data/MoleculeKit/`): single-chain AlphaFold3 inference code, TrRosetta-style distance-restraint folding, PDB/mmCIF and SMILES readers/writers, and a protein-structure viewer. The AlphaFold3 component is inference code and requires externally supplied model weights; TrRosetta-style folding can use a physics prior when no trained predictor is provided.
- **Docking, retrosynthesis, and enzyme design** (`analysis/AutoDock/`, `analysis/MetabolicRouter/`, `analysis/ProteinTools/`): managed Vina-style docking and pose-search components (library-level MiniDock implementation), RetroPath-style retrosynthetic route search, CataPro-style enzyme kinetic prediction, protein-family embedding/clustering tools, protease cleavage simulation, and NSGA-II-based protein optimization. CataPro workflows require external model weights and encoders.
- **Protein interaction and structure-feature tools** (`analysis/ProteinTools/Embedding/`, `ProteinMatrix/`, `ProteinTools.Interactions/`): protein embeddings, k-mer/TF-IDF family clustering, and Bayesian protein-protein interaction models.

### Data standards, databases, and visualization

- **Biological data standards** (`models/`, `foundation/`): object models and parsers for SBML, BioPAX, BIOM (v1.0 JSON and v2.0/v2.1 HDF5), PathVisio GPML, OBO ontologies, and PSI-MI MITAB/MIF interaction formats.
- **Biological database readers** (`models/BioCyc/`, `data/`, `core/Bio.Assembly/`, `core/Bio.Annotation/`): BioCyc/MetaCyc PGDB data, Gene Ontology/OBO and GAF annotations, Reactome, Rhea, BRENDA, SABIO-RK, STRING, RegPrecise/RegulonDB, Pfam/Xfam, NCBI GenBank/taxonomy, GFF/PTF, and related annotation tables.
- **Visualization** (`visualize/ChromosomeMap/`, `visualize/SyntenyVisual/`, `visualize/Metabopolis/`, `visualize/DataVisualizationExtensions/`): circular and linear chromosome/plasmid maps, comparative synteny plots, heuristic pathway-map layout and routing, enrichment/volcano/heatmap/UpSet plots, and publication-oriented graphics helpers.
- **Command-line front ends** (`CLI_tools/`): executable tools for sequence, enrichment, KEGG, metagenome, proteomics, and annotation workflows. Target frameworks vary across this directory; some older projects remain on .NET Framework and are not part of the primary solution.

### External tool integrations

The projects under `src/interops/` provide integration layers, parsers, and supporting workflows for external programs and file formats:

- `src/interops/localblast/`: BLAST+ and DIAMOND command generation, parallel batch search, BLAST result parsing, best-hit/bidirectional-best-hit processing, protein clustering, pangenome analysis, and assembly helpers.
- `src/interops/meme_suite/`: MEME, MAST, and TomTom command wrappers; parsers for MEME/MAST/TomTom outputs; motif scanning and virtual-footprint workflows.
- `src/interops/RNA-Seq/`: FASTQ/SAM/BAM and RNA-seq data models, assembly helpers, and a Rockhopper integration layer.
- `src/interops/visualize/`: Circos configuration and rendering APIs, Cytoscape network models (XGMML, cyjs, SIF, CYS) with cyREST automation, and PHYLIP/Newick/Nexus tree utilities.

External executables must be installed and configured separately when using the adapters that invoke them.

## R# scripting interface

Each directory under `src/workbench/R#/` is compiled as an R# API kit. Scripts import selected modules from a kit and call the exported functions directly:

```rsharp
imports "bioseq.patterns" from "seqtoolkit";
imports "bioseq.fasta" from "seqtoolkit";
```

The root R# package is loaded with `require(GCModeller)` when using the package wrapper. Individual kits can also be attached directly during development.

| Kit | Main scope |
|---|---|
| `seqtoolkit` | FASTA/sequence-pattern helpers, BLAST/HMMER workflows, primers, UniProt/GO terms, and Bifrost annotation interfaces. |
| `comparative_toolkit` | Genome signatures, pangenome analysis, and operon mapping. |
| `annotationKit` | BioCyc, NCBI, Reactome, Rhea, UniProt, OBO/DAG, GPR, metaTraits, and metabolic-network annotation interfaces. |
| `gokit` | Gene Ontology annotation, DAG, and file helpers. |
| `rnaseq` | FASTQ QC, quantification, and Rockhopper-related helpers. |
| `gseakit` | GSEA, GSVA, KEGG/KOBAS, background models, expression profiles, and UniProt helpers. |
| `kegg_kit` | KEGG repository, BRITE, pathway/metabolism/network queries, and reports. |
| `phenotype_kit` | Gene-expression analysis, WGCNA/PFSNet, MOFA/mixOmics interfaces, causal modelling, and sample metadata. |
| `metagenomics_kit` | BIOM/OTU tables, HMP and microbiome data, taxonomy, k-mers, and diversity helpers. |
| `proteomics_toolkit` | Label-free proteomics, PTF tables, and proteomics summaries. |
| `TRNtoolkit` | Transcriptional regulatory network construction, WGCNA, ARACNE, linear/motif analyses, miRNA, and RegPrecise interfaces. |
| `biosystem` | FBA, S-system/SGrid, SBML/SABIO-RK tools, Bayesian and neural network modelling, and metabolic-model APIs. |
| `vcellkit` | R# APIs for model editing and compilation, simulation setup, model-data XML helpers, and result analysis. |
| `molecular_kit` | PDB handling, AlphaFold3 inference, docking/Vina workflows, enzyme and kcat prediction, and protein optimization. |
| `visualkit` | Chromosome maps, synteny, UpSet plots, and general visual plotting. |
| `circoskit` | Circos documents, track plots, and configuration API. |
| `cytoscape_toolkit` | Cytoscape/PathVisio/XGMML models, automation, and KEGG/TRN visual helpers. |
| `kb` | PubMed and MeSH knowledge-base tools. |

`Rscript_shared` contains shared scripting helpers and is not a user-facing API kit.

### Example: sequence logo from a FASTA alignment

The following is a minimal version of [`test/demo/sequenceLogo.R`](test/demo/sequenceLogo.R), which imports the API kit modules from `seqtoolkit`:

```rsharp
imports "bioseq.patterns" from "seqtoolkit";
imports "bioseq.fasta" from "seqtoolkit";

let seq.fasta as string = ?"--seq" || stop("No sequence data provided!");
let logo.png as string = ?"--save" || `${seq.fasta}-seqlogo.png`;
let title as string = ?"--title" || basename(seq.fasta);

let msa = seq.fasta
|> read.fasta
|> MSA.of
;

bitmap(file = logo.png) {
    plot.seqLogo(msa, title);
}
```

## Getting started

### Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/) or a compatible MSBuild/Visual Studio installation.
- Git submodules initialized as needed, especially `src/R-sharp` and the runtime components under `src/runtime/`.
- For the full `src/GCModeller.slnx` build, the companion `Microsoft.VisualBasic.Drawing` repository must be checked out as a sibling directory of this repository (for example, `GCModeller` and `Microsoft.VisualBasic.Drawing` under the same parent directory).
- Some projects target `net10.0-windows`. Older projects under `CLI_tools/` use legacy non-SDK .NET Framework projects and require the corresponding targeting packs and MSBuild tooling to build separately.

### Build

From the repository root:

```powershell
dotnet build src/GCModeller.slnx -c Rsharp_app_release -p:Platform=x64
```

The primary solution targets .NET 10. If you modify the R# host or shared runtime base libraries, rebuild the R# system solution to refresh the host binaries and assemblies under `src/R-sharp/App/net10.0`:

```powershell
dotnet build src/R-sharp/R_system.NET5.slnx -c Rsharp_app_release -p:Platform=x64
```

### NuGet packages

GCModeller is developed on the sciBASIC.NET framework, and compiled `SMRUCC.genomics.*` binary DLL libraries are published as NuGet packages on the sciBASIC NuGet server.

- Browse published packages: <https://nuget.scibasic.net/tags.html?tag=gcmodeller>
- NuGet v3 package source: `https://nuget.scibasic.net/v3/index.json`

Register the feed and install a package from the command line:

```powershell
dotnet nuget add source https://nuget.scibasic.net/v3/index.json -n sciBASIC
dotnet add package SMRUCC.genomics.Core --source sciBASIC
```

To make restore reproducible across machines and CI, commit a `NuGet.config` with the package source:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <add key="sciBASIC" value="https://nuget.scibasic.net/v3/index.json" />
  </packageSources>
</configuration>
```

In Visual Studio, the same source can be added under **Tools → NuGet Package Manager → Package Manager Settings → Package Sources** with the name `sciBASIC` and the v3 feed URL above. Package downloads are anonymous. The [gcmodeller tag page](https://nuget.scibasic.net/tags.html?tag=gcmodeller) lists the currently published libraries and versions; source builds may contain changes that have not yet been published as packages.

### Run an R# script

The R# host resolves its runtime configuration and native libraries relative to its application directory, so start it from `src/R-sharp/App/net10.0`. `--attach` accepts the R# package root directory, not the `assembly` directory; multiple packages can be separated with `;`.

```powershell
cd src/R-sharp/App/net10.0
./R#.exe ../../../../test/demo/sequenceLogo.R --attach ../../../.. --debug=none --seq ../../../../test/demo/LexA.fasta --save LexA.png --title "LexA"
```

The complete demo also exports the alignment as JSON. See `test/demo/sequenceLogo.R` and the other scripts under `test/` for additional API usage examples.

### Optional dependencies

- **External bioinformatics programs**: BLAST+, DIAMOND, HMMER, MEME Suite, Circos, Cytoscape, and PHYLIP are only needed for the workflows and adapters that invoke them.
- **GNU R / Bioconductor**: required only by specific R-backed utilities, comparison tests, or legacy workflows under `analysis/` and `annotations/`; the core managed algorithms do not require a GNU R installation.
- **Model weights and large reference data**: AlphaFold3, CataPro, and some other model-based workflows expect model weights or reference databases to be supplied separately.
- **Optional GPU acceleration**: several tensor, embedding, and structural-inference components provide GPU/CUDA variants or backends; not every workflow requires GPU acceleration.

## Project status and contributing

GCModeller is a research-oriented, continuously evolving codebase. Interfaces, file formats, and module organization may change between versions, and different components have different levels of completeness. Validate workflows on your own data before relying on them in production settings.

- Contributions are welcome; please read [`CONTRIBUTING.md`](CONTRIBUTING.md) and [`CODE_OF_CONDUCT.md`](CODE_OF_CONDUCT.md).
- Project home: <http://gcmodeller.org>
- Source code: <https://github.com/SMRUCC/GCModeller>
- NuGet packages: <https://nuget.scibasic.net/tags.html?tag=gcmodeller>
- bio.tools entry: <https://bio.tools/gcmodeller>

## Citation and license

If you use GCModeller in academic work, cite it using the metadata in [`CITATION.cff`](CITATION.cff). The Zenodo DOI badge at the top of this file links to the archived releases.

GCModeller is distributed under the **GNU General Public License v3.0 or later**. See [`LICENSE`](LICENSE) for the full license text.
