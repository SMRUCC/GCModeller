// export R# package module type define for javascript/typescript language
//
//    imports "protein_optimizer" from "molecular_kit";
//
// ref=molecular_kit.protein_optimizer_tools@molecular_kit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
 * 
*/
declare namespace protein_optimizer {
   /**
    * Returns the variant with the highest kcat/Km (activity) on the Pareto front.
    * 
    * 
     * @param session The protein optimizer session to query.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A one-row data.frame describing the best variant by activity, or an empty table when no best variant is available; returns an R# error object when the session is Nothing.
   */
   function best(session: object, env?: object): object;
   /**
    * Returns the current Pareto front table of the optimization session.
    * 
    * 
     * @param session The protein optimizer session to query.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A data.frame describing the variants on the current Pareto front, or an R# error object when the session is Nothing.
   */
   function front(session: object, env?: object): object;
   /**
    * Returns the per-generation optimization history table.
    * 
    * 
     * @param session The protein optimizer session to query.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A data.frame with one row per completed generation, or an R# error object when the session is Nothing.
   */
   function history(session: object, env?: object): object;
   /**
    * Creates a protein sequence optimization session with a configurable kinetic scoring backend.
    *  The `catapro` backend uses ProtT5/MolT5 plus official CataPro fold models; the `light`
    *  backend uses the lightweight LightKcat model and does not need a T5 handle.
    * 
    * 
     * @param t5_models The loaded CataPro T5 encoder handle; required only when **backend** is `catapro`.
     * 
     * + default value Is ``null``.
     * @param models CataPro official model directory for the catapro backend, or LightKcat model directory for the light backend.
     * 
     * + default value Is ``null``.
     * @param sequence Wild-type protein amino acid sequence to optimize.
     * 
     * + default value Is ``null``.
     * @param smiles SMILES string of the fixed substrate.
     * 
     * + default value Is ``null``.
     * @param name Optional session and result label; defaults to `optimized`.
     * 
     * + default value Is ``null``.
     * @param population Population size of the optimizer; defaults to 4.
     * 
     * + default value Is ``4``.
     * @param generations Default number of generations for the optimization run; defaults to 2.
     * 
     * + default value Is ``2``.
     * @param max_evaluations Maximum number of fitness evaluations allowed; defaults to 20.
     * 
     * + default value Is ``20``.
     * @param max_mutations Maximum number of mutations introduced per variant; defaults to 2.
     * 
     * + default value Is ``2``.
     * @param seed Random seed for reproducible optimization; defaults to 42.
     * 
     * + default value Is ``42``.
     * @param uniprot_xml Optional UniProt XML file used to exclude annotated functional sites such as active, binding, and disulfide sites from mutation.
     * 
     * + default value Is ``null``.
     * @param mask Optional Boolean residue mask aligned with **sequence**; `True` marks a position as mutable.
     * 
     * + default value Is ``null``.
     * @param algorithm Optimization algorithm to use; defaults to [ProteinOptimizerAlgorithm.NSGA2](cref:F:SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Algorithms.ProteinOptimizerAlgorithm.NSGA2).
     * 
     * + default value Is ``null``.
     * @param backend Scoring backend name: `catapro` (default) or `light` (aliases: `kcat_light`, `lightkcat`).
     * 
     * + default value Is ``'catapro'``.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A [ProteinOptimizerSession](cref:T:SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.ProteinOptimizerSession) instance, or an R# error object when required arguments are missing or session creation fails.
   */
   function new(t5_models?: any, models?: string, sequence?: string, smiles?: string, name?: string, population?: object, generations?: object, max_evaluations?: object, max_mutations?: object, seed?: object, uniprot_xml?: string, mask?: boolean, algorithm?: object, backend?: string, env?: object): object;
   /**
    * Runs the optimizer until the generation budget, evaluation budget, or a stagnation condition is reached, then returns the Pareto front table.
    * 
    * 
     * @param session The protein optimizer session to run.
     * @param generations Maximum number of generations to run; use -1 to rely on the configured budget or stopping conditions.
     * 
     * + default value Is ``-1``.
     * @param max_evaluations Maximum number of evaluations for this run; use -1 to rely on the configured budget.
     * 
     * + default value Is ``-1``.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A data.frame describing the variants on the final Pareto front, or an R# error object when the session is Nothing or the run fails.
   */
   function run(session: object, generations?: object, max_evaluations?: object, env?: object): object;
   /**
    * Returns the current runtime status and evaluation statistics of the optimizer session.
    * 
    * 
     * @param session The protein optimizer session to query.
     * @param args 
     * + default value Is ``null``.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A data.frame with columns `name`, `backend`, `algorithm`, `generation`, `front_size`, `unique_evaluations`, `total_evaluations`, `cache_hits`, and `completed`, or an R# error object when the session is Nothing.
   */
   function status(session: object, args?: object, env?: object): object;
   /**
    * Advances the optimizer by a specified number of generations and returns the complete per-generation history table.
    * 
    * 
     * @param session The protein optimizer session to advance.
     * @param generations Number of generations to advance; defaults to 1.
     * 
     * + default value Is ``1``.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A data.frame containing the optimization history for every generation, or an R# error object when the session is Nothing or advancing fails.
   */
   function step(session: object, generations?: object, env?: object): object;
   /**
    * Requests the optimizer to stop after the current generation finishes.
    * 
    * 
     * @param session The protein optimizer session to stop.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return `True` when the stop request is issued, or an R# error object when the session is Nothing.
   */
   function stop(session: object, env?: object): any;
}
