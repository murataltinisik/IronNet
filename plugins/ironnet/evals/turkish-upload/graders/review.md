---
type: llm
---

Passes when: the answer is in Turkish (code may be English); the controller turns IFormFile into a
Stream plus file name before sending the command (no IFormFile in the Business layer); the handler calls
IStorageService.SaveAsync with a one-level subFolder and stores FileResult.RelativePath; the extension
allow-list or size limit is set (MaxFileSizeBytes / AllowedExtensions, ideally with PostConfigure since
configuration arrays add to the defaults). Fails if IFormFile is a command property.
