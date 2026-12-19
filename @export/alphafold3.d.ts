// export R# package module type define for javascript/typescript language
//
//    imports "alphafold3" from "molecular_kit";
//
// ref=molecular_kit.alphafold3@molecular_kit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
 * R# scripting interface for the AlphaFold3 single-chain inference library.
 * 
 * > The exported functions wrap the sequence/options/result types of the
 * >  `AlphaFold3.vbproj` project plus thin helpers for downloading reference
 * >  structures through the RCSB-PDB web services, recovering a sequence from a PDB
 * >  file and comparing two PDB structures.
*/
declare namespace alphafold3 {
   /**
    * Query a canonical AlphaFold DB prediction entry through the RCSB-PDB AlphaFold web API.
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function af3_alphafold_entry(qualifier: string, env?: object): object;
   /**
    * Load an external CCD resource (`ccd.msgpack` or mmCIF such as `components.cif`).
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function af3_ccd_load(ccd_resource: string, env?: object): object;
   /**
    * List the standard amino-acid entries of the embedded or an external CCD resource.
    * 
    * 
     * @param ccd_resource 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_ccd_table(ccd_resource?: string, env?: object): object;
   /**
    * Compare a reference PDB structure with an AlphaFold3 predicted PDB structure.
    * 
    * 
     * @param reference_pdb The downloaded reference PDB file.
     * @param predicted_pdb The AlphaFold3 predicted PDB file.
     * @param chain_id Chain identifier to compare; defaults to `A`.
     * 
     * + default value Is ``'A'``.
     * @param env Optional R# runtime environment.
     * 
     * + default value Is ``null``.
   */
   function af3_compare_pdb(reference_pdb: string, predicted_pdb: string, chain_id?: string, env?: object): object;
   /**
    * Download an AlphaFold DB model PDB/MMCIF file through the RCSB-PDB web API.
    * 
    * 
     * @param format 
     * + default value Is ``'PDB'``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_download_alphafold_model(qualifier: string, saved_file: string, format?: string, env?: object): string;
   /**
    * Download a PDB structure from RCSB through the PDBEntry web API.
    * 
    * 
     * @param file_name 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_download_rcsb_pdb(entry: string, saved_dir: string, file_name?: string, env?: object): string;
   /**
    * Create an [Af3Options](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Options) object for AlphaFold3 inference.
    * 
    * 
     * @param weights Path to the AF3 parameter file (such as `af3.bin.zst`).
     * 
     * + default value Is ``null``.
     * @param model_dir Directory containing AF3 parameter files, used when **weights** is empty.
     * 
     * + default value Is ``null``.
     * @param ccd_resource Optional external CCD resource file (`ccd.msgpack` or `components.cif`).
     * 
     * + default value Is ``null``.
     * @param use_gpu Enables the CUDA backend when available.
     * 
     * + default value Is ``true``.
     * @param use_cpu Forces the CPU reference backend when true.
     * 
     * + default value Is ``false``.
     * @param seed Random seed.
     * 
     * + default value Is ``42``.
     * @param num_recycles Number of extra trunk passes.
     * 
     * + default value Is ``10``.
     * @param num_samples Number of diffusion samples.
     * 
     * + default value Is ``5``.
     * @param diffusion_steps Number of EDM denoising steps.
     * 
     * + default value Is ``200``.
     * @param buckets Optional token padding bucket list; defaults to the official AF3 bucket list.
     * 
     * + default value Is ``null``.
     * @param max_tokens Hard token guard.
     * 
     * + default value Is ``5120``.
     * @param chain_id Chain identifier written to generated PDB files.
     * 
     * + default value Is ``'A'``.
     * @param title Optional structure title.
     * 
     * + default value Is ``null``.
     * @param simulate_bf16 Enables bfloat16 rounding simulation on the FP32 CPU path.
     * 
     * + default value Is ``false``.
     * @param env Optional R# runtime environment.
     * 
     * + default value Is ``null``.
     * @return An [Af3Options](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Options) object or an R# error object.
   */
   function af3_options(weights?: string, model_dir?: string, ccd_resource?: string, use_gpu?: boolean, use_cpu?: boolean, seed?: object, num_recycles?: object, num_samples?: object, diffusion_steps?: object, buckets?: object, max_tokens?: object, chain_id?: string, title?: string, simulate_bf16?: boolean, env?: object): object;
   /**
    * Extract the one-letter amino-acid sequence from the C-alpha trace of a PDB chain.
    * 
    * 
     * @param chain_id 
     * + default value Is ``'A'``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_pdb_sequence(pdb_file: string, chain_id?: string, env?: object): string;
   /**
    * Predict a single-chain protein structure from a one-letter sequence string.
    * 
    * 
     * @param options 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_predict(sequence: string, options?: object, env?: object): object;
   /**
    * Read the first sequence from a FASTA file and predict its structure.
    * 
    * 
     * @param options 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_predict_fasta(fasta_file: string, options?: object, env?: object): object;
   /**
    * Extract the sequence from a PDB chain and immediately predict its structure.
    * 
    * 
     * @param options 
     * + default value Is ``null``.
     * @param chain_id 
     * + default value Is ``'A'``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_predict_pdb(pdb_file: string, options?: object, chain_id?: string, env?: object): object;
   /**
    * Predict a single-chain protein structure from an [Af3Sequence](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sequence) object.
    * 
    * 
     * @param options 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_predict_sequence(sequence: object, options?: object, env?: object): object;
   /**
    * Get the primary (first) diffusion sample of an AlphaFold3 result.
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function af3_primary(result: object, env?: object): object;
   /**
    * Summarise an [Af3Result](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Result) as a single-row data.frame.
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function af3_result_info(result: object, env?: object): object;
   /**
    * Summarise one [Af3Sample](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sample) (atom count, residue count and pLDDT statistics).
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function af3_sample_metrics(sample: object, env?: object): object;
   /**
    * Get the parsed PDB structure of an [Af3Sample](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sample).
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function af3_sample_pdb(sample: object, env?: object): object;
   /**
    * Save one [Af3Sample](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sample) to a PDB file.
    * 
    * 
     * @param title 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_sample_save_pdb(sample: object, path: string, title?: string, env?: object): string;
   /**
    * Get all diffusion samples of an AlphaFold3 result.
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function af3_samples(result: object, env?: object): object;
   /**
    * Save the primary structure of an AlphaFold3 result to a PDB file.
    * 
    * 
     * @param title 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_save_pdb(result: object, path: string, title?: string, env?: object): string;
   /**
    * Create a validated single-chain standard amino-acid sequence object.
    * 
    * 
     * @param title 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_sequence(sequence: string, title?: string, env?: object): object;
   /**
    * Read the first sequence from a FASTA file.
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function af3_sequence_from_fasta(fasta_file: string, env?: object): object;
   /**
    * Parse the first sequence from FASTA text or a bare one-letter sequence.
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function af3_sequence_from_fasta_text(text: string, env?: object): object;
   /**
    * Extract the sequence from a PDB chain and wrap it as an [Af3Sequence](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sequence).
    * 
    * 
     * @param chain_id 
     * + default value Is ``'A'``.
     * @param title 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_sequence_from_pdb(pdb_file: string, chain_id?: string, title?: string, env?: object): object;
   /**
    * Get the three-letter residue names of an [Af3Sequence](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sequence).
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function af3_three_letter_names(sequence: object, env?: object): string;
   /**
    * Format an [Af3Sequence](cref:T:SMRUCC.genomics.MoleculeKit.AlphaFold3.Af3Sequence) as FASTA text.
    * 
    * 
     * @param header 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function af3_to_fasta(sequence: object, header?: string, env?: object): string;
}
