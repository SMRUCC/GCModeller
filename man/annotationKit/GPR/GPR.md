# GPR

R# API wrappers for the gene-protein-reaction (GPR) association workflow.
> This module exposes three operations: create a scoring parameter object with
>  `options`, construct a metabolic associator with `new`, and materialize
>  gene-to-reaction links with `make_link`.

+ [options](GPR/options.1) Creates a parameter object that carries all scoring weights, thresholds, and
+ [new](GPR/new.1) Creates a metabolic associator from an annotated genome and a set of reference pathways.
+ [make_link](GPR/make_link.1) Runs the GPR association pipeline and returns gene-to-reaction links.
+ [as_tabular](GPR/as_tabular.1) 
+ [kegg_pathways](GPR/kegg_pathways.1) 
