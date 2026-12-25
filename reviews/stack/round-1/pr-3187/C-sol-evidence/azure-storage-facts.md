Verified against Microsoft Learn on 2026-12-24:

- https://learn.microsoft.com/en-us/azure/app-service/operating-system-functionality#types-of-file-access-granted-to-an-app : `%SystemDrive%/local` is per-app temporary storage; file changes are not persistent across app restarts.
- https://learn.microsoft.com/en-us/azure/app-service/configure-custom-container#use-persistent-shared-storage : Linux container data outside `/home` or mounted Azure storage paths is not persistent during restarts.

These facts contradict recommending `/tmp` / `D:\local` as the migration's local database alternative without warning about loss of persistence. No Azure instance was started for this review.
