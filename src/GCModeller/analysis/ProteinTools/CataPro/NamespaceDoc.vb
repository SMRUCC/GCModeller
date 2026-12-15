''' <summary>
''' # CataPro
''' 
''' Predicting enzyme kinetic parameters is a crucial task in enzyme discovery and enzyme engineering. 
''' Here, we propose a new enzyme kinetic parameter prediction algorithm called CataPro, based on protein 
''' language models, small molecule language models, and molecular fingerprints. We collected the latest
''' turnover number (kcat), Michaelis constant (Km), and catalytic efficiency (kcat/Km) data from 
''' the BRENDA and SABIO-RK databases. By clustering these data based on 0.4 protein sequence similarity, 
''' we obtained the corresponding 10-fold cross-validation datasets. CataPro was trained on these unbiased 
''' 10-fold cross-validation datasets, demonstrating superior performance compared to previous predictors 
''' in predicting kcat, Km, and kcat/Km.
''' </summary>
Module NamespaceDoc
End Module
