.intel_syntax noprefix
.text

.globl dns_slurp
dns_slurp:
    pop rax
    mov qword ptr [rbp - 8], 0
    mov qword ptr [rbp - 16], rdi
    xor edi, edi
    mov esi, 4096
    mov edx, 3
    mov r10d, 0x22
    mov r8, -1
    xor r9d, r9d
    mov eax, 9
    syscall
    test rax, rax
    js slurp_fail
    mov qword ptr [rbp - 8], rax
    mov rsi, rax
    mov rdi, qword ptr [rbp - 16]
    mov edx, 4096
    xor eax, eax
    syscall
    mov r8d, eax
    mov rdi, qword ptr [rbp - 16]
    mov eax, 3
    syscall
    test r8d, r8d
    jle slurp_bad
    mov rsi, qword ptr [rbp - 8]
    .byte 0xe9
    .long 0
slurp_bad:
    mov rdi, qword ptr [rbp - 8]
    mov esi, 4096
    mov eax, 11
    syscall
slurp_fail:
    mov qword ptr [rbp - 8], 0
    xor eax, eax
    xor edx, edx
    .byte 0xe9
    .long 0

.globl slurp_fini
slurp_fini:
    push rax
    push rdx
    mov rdi, qword ptr [rbp - 8]
    test rdi, rdi
    jz slurp_go
    mov qword ptr [rbp - 8], 0
    mov esi, 4096
    mov eax, 11
    syscall
slurp_go:
    pop rdx
    pop rax
    .byte 0xe9
    .long 0
