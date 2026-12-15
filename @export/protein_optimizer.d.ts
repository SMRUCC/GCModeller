// export R# package module type define for javascript/typescript language
//
//    imports "protein_optimizer" from "molecular_kit";
//
// ref=molecular_kit.protein_optimizer_tools@molecular_kit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
*/
declare namespace protein_optimizer {
   /**
     * @param env default value Is ``null``.
   */
   function best(session: object, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function front(session: object, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function history(session: object, env?: object): object;
   /**
     * @param name default value Is ``null``.
     * @param population default value Is ``4``.
     * @param generations default value Is ``2``.
     * @param max_evaluations default value Is ``20``.
     * @param max_mutations default value Is ``2``.
     * @param seed default value Is ``42``.
     * @param uniprot_xml default value Is ``null``.
     * @param mask default value Is ``null``.
     * @param algorithm default value Is ``null``.
     * @param env default value Is ``null``.
   */
   function new(t5_models: object, models: string, sequence: string, smiles: string, name?: string, population?: object, generations?: object, max_evaluations?: object, max_mutations?: object, seed?: object, uniprot_xml?: string, mask?: boolean, algorithm?: object, env?: object): object;
   /**
     * @param generations default value Is ``-1``.
     * @param max_evaluations default value Is ``-1``.
     * @param env default value Is ``null``.
   */
   function run(session: object, generations?: object, max_evaluations?: object, env?: object): object;
   /**
     * @param args default value Is ``null``.
     * @param env default value Is ``null``.
   */
   function status(session: object, args?: object, env?: object): object;
   /**
     * @param generations default value Is ``1``.
     * @param env default value Is ``null``.
   */
   function step(session: object, generations?: object, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function stop(session: object, env?: object): any;
}
