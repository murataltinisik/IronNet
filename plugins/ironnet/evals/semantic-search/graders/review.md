---
type: llm
---

Passes when: the answer is in Turkish (code in English); embeddings are configured with OpenAI or Ollama
(not Anthropic, which has none) under IronNet:Services:AI:Embeddings; AddEfVectorStore<TContext>() and
ApplyIronNetVectors() keep vectors in the database; IndexAsync is called when an article is created or
updated and RemoveAsync when it is deleted; the question uses AnswerAsync (or SearchAsync) and mentions that
results must be filtered by permission or tenant. Fails if it claims Claude produces embeddings, or if
articles are never removed from the index.
