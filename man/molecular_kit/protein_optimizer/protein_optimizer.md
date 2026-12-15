# protein_optimizer



+ [new](protein_optimizer/new.1) Creates a protein sequence optimization session by binding the ProtT5/MolT5 encoders, the official CataPro models, the wild-type sequence, and a fixed substrate SMILES.
+ [step](protein_optimizer/step.1) Advances the optimizer by a specified number of generations and returns the complete per-generation history table.
+ [run](protein_optimizer/run.1) Runs the optimizer until the generation budget, evaluation budget, or a stagnation condition is reached, then returns the Pareto front table.
+ [front](protein_optimizer/front.1) Returns the current Pareto front table of the optimization session.
+ [best](protein_optimizer/best.1) Returns the variant with the highest kcat/Km (activity) on the Pareto front.
+ [history](protein_optimizer/history.1) Returns the per-generation optimization history table.
+ [stop](protein_optimizer/stop.1) Requests the optimizer to stop after the current generation finishes.
+ [status](protein_optimizer/status.1) Returns the current runtime status and evaluation statistics of the optimizer session.
