imports "protein_optimizer" from "molecular_kit";

let session = protein_optimizer::new(
    models = "G:/GCModeller/test/kcat_light_model",
    sequence = "MTESPTTHHGAAPPDSVATPV",
    smiles = "CCO",
    name = "light_smoke",
    population = 4,
    generations = 2,
    max_evaluations = 8,
    max_mutations = 2,
    seed = 42,
    backend = "light",
    algorithm = "nsga2");
print(protein_optimizer::status(session));
let front = protein_optimizer::run(session, 2, 8);
print(front);
print(protein_optimizer::status(session));
