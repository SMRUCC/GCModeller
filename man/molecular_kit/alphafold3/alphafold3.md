# alphafold3

R# scripting interface for the AlphaFold3 single-chain inference library.
> The exported functions wrap the sequence/options/result types of the
>  `AlphaFold3.vbproj` project plus thin helpers for downloading reference
>  structures through the RCSB-PDB web services, recovering a sequence from a PDB
>  file and comparing two PDB structures.

+ [af3_sequence](alphafold3/af3_sequence.1) Create a validated single-chain standard amino-acid sequence object.
+ [af3_sequence_from_fasta](alphafold3/af3_sequence_from_fasta.1) Read the first sequence from a FASTA file.
+ [af3_sequence_from_fasta_text](alphafold3/af3_sequence_from_fasta_text.1) Parse the first sequence from FASTA text or a bare one-letter sequence.
+ [af3_pdb_sequence](alphafold3/af3_pdb_sequence.1) Extract the one-letter amino-acid sequence from the C-alpha trace of a PDB chain.
+ [af3_sequence_from_pdb](alphafold3/af3_sequence_from_pdb.1) Extract the sequence from a PDB chain and wrap it as an [Af3Sequence](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sequence).
+ [af3_to_fasta](alphafold3/af3_to_fasta.1) Format an [Af3Sequence](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sequence) as FASTA text.
+ [af3_three_letter_names](alphafold3/af3_three_letter_names.1) Get the three-letter residue names of an [Af3Sequence](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sequence).
+ [af3_options](alphafold3/af3_options.1) Create an [Af3Options](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Options) object for AlphaFold3 inference.
+ [af3_ccd_load](alphafold3/af3_ccd_load.1) Load an external CCD resource (`ccd.msgpack` or mmCIF such as `components.cif`).
+ [af3_ccd_table](alphafold3/af3_ccd_table.1) List the standard amino-acid entries of the embedded or an external CCD resource.
+ [af3_predict](alphafold3/af3_predict.1) Predict a single-chain protein structure from a one-letter sequence string.
+ [af3_predict_sequence](alphafold3/af3_predict_sequence.1) Predict a single-chain protein structure from an [Af3Sequence](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sequence) object.
+ [af3_predict_fasta](alphafold3/af3_predict_fasta.1) Read the first sequence from a FASTA file and predict its structure.
+ [af3_predict_pdb](alphafold3/af3_predict_pdb.1) Extract the sequence from a PDB chain and immediately predict its structure.
+ [af3_samples](alphafold3/af3_samples.1) Get all diffusion samples of an AlphaFold3 result.
+ [af3_primary](alphafold3/af3_primary.1) Get the primary (first) diffusion sample of an AlphaFold3 result.
+ [af3_save_pdb](alphafold3/af3_save_pdb.1) Save the primary structure of an AlphaFold3 result to a PDB file.
+ [af3_sample_save_pdb](alphafold3/af3_sample_save_pdb.1) Save one [Af3Sample](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sample) to a PDB file.
+ [af3_sample_pdb](alphafold3/af3_sample_pdb.1) Get the parsed PDB structure of an [Af3Sample](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sample).
+ [af3_result_info](alphafold3/af3_result_info.1) Summarise an [Af3Result](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Result) as a single-row data.frame.
+ [af3_sample_metrics](alphafold3/af3_sample_metrics.1) Summarise one [Af3Sample](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sample) (atom count, residue count and pLDDT statistics).
+ [af3_alphafold_entry](alphafold3/af3_alphafold_entry.1) Query a canonical AlphaFold DB prediction entry through the RCSB-PDB AlphaFold web API.
+ [af3_download_alphafold_model](alphafold3/af3_download_alphafold_model.1) Download an AlphaFold DB model PDB/MMCIF file through the RCSB-PDB web API.
+ [af3_download_rcsb_pdb](alphafold3/af3_download_rcsb_pdb.1) Download a PDB structure from RCSB through the PDBEntry web API.
+ [af3_compare_pdb](alphafold3/af3_compare_pdb.1) Compare a reference PDB structure with an AlphaFold3 predicted PDB structure.
