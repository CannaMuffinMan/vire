.intel_syntax noprefix
.text

# rsi = dotted IPv4. eax = little-endian address, or 0.
.globl parse_ip
parse_ip:
    xor eax, eax
    xor edi, edi
    xor edx, edx
    xor ecx, ecx
pi_oct:
    cmp ecx, 16
    jge pi_done
    movzx r8d, byte ptr [rsi+rcx]
    test r8b, r8b
    jz pi_done
    cmp r8b, '.'
    je pi_dot
    cmp r8b, '0'
    jb pi_bad
    cmp r8b, '9'
    ja pi_bad
    imul edx, edx, 10
    sub r8d, '0'
    add edx, r8d
    cmp edx, 255
    ja pi_bad
    inc ecx
    jmp pi_oct
pi_dot:
    cmp edi, 3
    jge pi_bad
    shl eax, 8
    or eax, edx
    xor edx, edx
    inc edi
    inc ecx
    jmp pi_oct
pi_done:
    cmp edi, 3
    jne pi_bad
    shl eax, 8
    or eax, edx
    bswap eax
    ret
pi_bad:
    xor eax, eax
    ret

# eax = byte count. Buffer is [rbp-128]. Jump to blob_epi with eax=ip, edx=53, or both 0.
.globl dns_scan
dns_scan:
    mov r8d, eax
    lea rsi, [rbp-0x80]
    xor ecx, ecx
sc_i:
    cmp ecx, r8d
    jge sc_fail
    mov r11d, ecx
    test ecx, ecx
    jz sc_kw
    movzx eax, byte ptr [rsi+rcx-1]
    cmp al, 10
    je sc_kw
    cmp al, 13
    je sc_kw
    cmp al, ' '
    je sc_kw
    cmp al, 9
    je sc_kw
    jmp sc_step
sc_kw:
    lea edx, [rcx+10]
    cmp edx, r8d
    jg sc_step
    lea r9, [rip+nsneedle]
    xor eax, eax
sc_c:
    cmp eax, 10
    jge sc_sp
    movzx edi, byte ptr [rsi+rcx]
    movzx r10d, byte ptr [r9+rax]
    cmp dil, r10b
    jne sc_step
    inc ecx
    inc eax
    jmp sc_c
sc_sp:
    cmp ecx, r8d
    jge sc_resume
    movzx eax, byte ptr [rsi+rcx]
    cmp al, ' '
    je sc_sp1
    cmp al, 9
    je sc_sp1
    jmp sc_ip
sc_sp1:
    inc ecx
    jmp sc_sp
sc_ip:
    xor eax, eax
    xor edi, edi
    xor edx, edx
sc_oct:
    cmp ecx, r8d
    jge sc_end
    movzx r9d, byte ptr [rsi+rcx]
    cmp r9b, '.'
    je sc_dot
    cmp r9b, '0'
    jb sc_end
    cmp r9b, '9'
    ja sc_end
    imul edx, edx, 10
    sub r9d, '0'
    add edx, r9d
    cmp edx, 255
    ja sc_resume
    inc ecx
    jmp sc_oct
sc_dot:
    cmp edi, 3
    jge sc_resume
    shl eax, 8
    or eax, edx
    xor edx, edx
    inc edi
    inc ecx
    jmp sc_oct
sc_end:
    cmp edi, 3
    jne sc_resume
    shl eax, 8
    or eax, edx
    bswap eax
    test eax, eax
    jz sc_resume
    mov edx, 53
    jmp blob_epi
sc_step:
    mov ecx, r11d
    inc ecx
    jmp sc_i
sc_resume:
    mov ecx, r11d
    add ecx, 10
    jmp sc_i
sc_fail:
    xor eax, eax
    xor edx, edx
    jmp blob_epi

nsneedle:
    .ascii "nameserver"

# Called in place of dns_ns. eax/edx still hold the result on return.
.globl dns_init
dns_init:
    sub rsp, 8
    call blob_ns
    add rsp, 8
    test eax, eax
    jz init_bad
    test edx, edx
    jz init_bad
    mov r8d, eax
    mov r9d, edx
    mov dword ptr [rbp-0x60], 1
    mov dword ptr [rbp-0x64], 0
    mov dword ptr [rbp-0x68], 0
    mov dword ptr [rbp-0x58], 0
    xor eax, eax
    mov [rbp-0x70], rax
    mov [rbp-0x78], rax
    mov [rbp-0x80], rax
    mov [rbp-0x88], rax
    mov [rbp-0x90], rax
    mov eax, r8d
    mov edx, r9d
    ret
init_bad:
    add rsp, 8
    jmp blob_fail

.globl dns_bindfix
dns_bindfix:
    cmp dword ptr [rbp-0x20], 0x0100007f
    je bind_keep
    mov dword ptr [rbp-0x4c], 0
bind_keep:
    mov rcx, [rbp-0x30]
    lea rdx, [rbp-0x50]
    jmp blob_bind

.globl dns_timeout
dns_timeout:
    mov dword ptr [rbp-0x58], 0
    jmp decide_retry

# jmp target. rcx=pkt edx=len. r8d id is also in [rbp-0x20]. r9d qtype is [rbp-0x60].
.globl dns_take
dns_take:
    mov [rbp-0x48], rcx
    mov [rbp-0x40], edx
    cmp edx, 12
    jb take_bad
    cmp edx, 512
    ja take_bad
    movzx eax, byte ptr [rcx]
    shl eax, 8
    movzx esi, byte ptr [rcx+1]
    or eax, esi
    cmp eax, dword ptr [rbp-0x20]
    jne take_bad
    movzx eax, byte ptr [rcx+2]
    shl eax, 8
    movzx esi, byte ptr [rcx+3]
    or eax, esi
    test eax, 0x8000
    jz take_bad
    test eax, 0x7800
    jnz take_bad
    mov esi, eax
    and esi, 15
    cmp esi, 0
    je take_qd
    cmp esi, 3
    je take_nx
    mov dword ptr [rbp-0x58], 1
    jmp decide
take_nx:
    cmp dword ptr [rbp-0x60], 1
    jne take_nodata
    mov dword ptr [rbp-0x58], 3
    jmp decide
take_nodata:
    mov dword ptr [rbp-0x58], 1
    jmp decide
take_qd:
    movzx eax, byte ptr [rcx+4]
    shl eax, 8
    movzx esi, byte ptr [rcx+5]
    or eax, esi
    cmp eax, 1
    jne take_bad
    movzx eax, byte ptr [rcx+6]
    shl eax, 8
    movzx esi, byte ptr [rcx+7]
    or eax, esi
    cmp eax, 32
    ja take_bad
    mov [rbp-0x3c], eax
    mov dword ptr [rbp-0x34], 0
    mov rcx, [rbp-0x48]
    mov edx, [rbp-0x40]
    mov r8d, 12
    call blob_skip
    test eax, eax
    js take_bad
    add eax, 4
    cmp eax, dword ptr [rbp-0x40]
    ja take_bad
    mov [rbp-0x38], eax
    xor edi, edi
an_loop:
    cmp edi, dword ptr [rbp-0x3c]
    jge an_done
    mov [rbp-0x2c], edi
    mov rcx, [rbp-0x48]
    mov edx, [rbp-0x40]
    mov r8d, [rbp-0x38]
    call blob_skip
    test eax, eax
    js take_bad
    mov [rbp-0x38], eax
    mov eax, [rbp-0x38]
    add eax, 10
    cmp eax, dword ptr [rbp-0x40]
    ja take_bad
    mov rcx, [rbp-0x48]
    mov eax, [rbp-0x38]
    movzx esi, byte ptr [rcx+rax]
    shl esi, 8
    movzx r8d, byte ptr [rcx+rax+1]
    or esi, r8d
    movzx r8d, byte ptr [rcx+rax+2]
    shl r8d, 8
    movzx r9d, byte ptr [rcx+rax+3]
    or r8d, r9d
    movzx r9d, byte ptr [rcx+rax+8]
    shl r9d, 8
    movzx r10d, byte ptr [rcx+rax+9]
    or r9d, r10d
    mov r10d, [rbp-0x38]
    add r10d, 10
    mov eax, r10d
    add eax, r9d
    cmp eax, dword ptr [rbp-0x40]
    ja take_bad
    mov [rbp-0x50], esi
    mov [rbp-0x54], r9d
    mov [rbp-0x5c], r10d
    cmp r8d, 1
    jne an_next
    mov eax, dword ptr [rbp-0x60]
    cmp esi, eax
    jne maybe_cname
    cmp eax, 1
    jne try6
    cmp dword ptr [rbp-0x54], 4
    jne an_next
    mov rcx, [rbp-0x48]
    mov eax, [rbp-0x5c]
    add rcx, rax
    mov edx, 4
    call blob_fmta
    jmp do_push
try6:
    cmp eax, 28
    jne an_next
    cmp dword ptr [rbp-0x54], 16
    jne an_next
    mov rcx, [rbp-0x48]
    mov eax, [rbp-0x5c]
    add rcx, rax
    call fmt_aaaa
    jmp do_push
maybe_cname:
    cmp esi, 5
    jne an_next
    cmp qword ptr [rbp-0x70], 0
    jne an_next
    mov rcx, [rbp-0x48]
    mov edx, [rbp-0x5c]
    add edx, dword ptr [rbp-0x54]
    mov r8d, [rbp-0x5c]
    call decode_cname
    test rax, rax
    jz an_next
    mov [rbp-0x70], rax
    jmp an_next
do_push:
    mov qword ptr [r13], 2
    mov [r13+8], rdx
    add r13, 16
    call rt_push
    inc dword ptr [rbp-0x34]
an_next:
    mov eax, [rbp-0x5c]
    add eax, dword ptr [rbp-0x54]
    mov [rbp-0x38], eax
    mov edi, [rbp-0x2c]
    inc edi
    jmp an_loop
an_done:
    cmp dword ptr [rbp-0x34], 0
    jne has_ans
    cmp qword ptr [rbp-0x70], 0
    jne has_cn
    mov dword ptr [rbp-0x58], 1
    jmp decide
has_ans:
    mov dword ptr [rbp-0x58], 2
    jmp decide
has_cn:
    mov dword ptr [rbp-0x58], 4
    jmp decide
take_bad:
    mov dword ptr [rbp-0x58], 0
    jmp decide

# rcx = 16 address bytes. rdx = text on return. Preserves nothing the caller still needs in regs.
fmt_aaaa:
    mov rsi, rcx
    mov ecx, 64
    sub rsp, 8
    call rt_alloc
    add rsp, 8
    or dword ptr [rax-8], 1
    mov r8, rax
    mov r9, rsi
    xor edi, edi
    xor r10d, r10d
fa_g:
    cmp r10d, 8
    jge fa_done
    test r10d, r10d
    jz fa_nc
    mov byte ptr [r8+rdi+8], ':'
    inc edi
fa_nc:
    movzx eax, byte ptr [r9+r10*2]
    shl eax, 8
    movzx ecx, byte ptr [r9+r10*2+1]
    or eax, ecx
    xor r11d, r11d
    mov ecx, 12
fa_n:
    mov edx, eax
    shr edx, cl
    and edx, 15
    cmp ecx, 0
    je fa_emit
    test r11d, r11d
    jnz fa_emit
    test edx, edx
    jz fa_skip
fa_emit:
    mov r11d, 1
    cmp edx, 10
    jb fa_dig
    add edx, 87
    jmp fa_put
fa_dig:
    add edx, '0'
fa_put:
    mov [r8+rdi+8], dl
    inc edi
fa_skip:
    sub ecx, 4
    cmp ecx, 0
    jge fa_n
    inc r10d
    jmp fa_g
fa_done:
    mov [r8], rdi
    mov byte ptr [r8+rdi+8], 0
    mov rdx, r8
    ret

# rcx pkt, edx len, r8d name offset. rax = text or 0.
decode_cname:
    mov r11, rcx
    mov r10d, edx
    mov esi, r8d
    mov ecx, 272
    push r11
    push r10
    sub rsp, 8
    call rt_alloc
    add rsp, 8
    pop r10
    pop r11
    or dword ptr [rax-8], 1
    mov r9, rax
    xor edi, edi
    mov dword ptr [rbp-0x24], 0
dc_loop:
    cmp esi, r10d
    jae dc_fail
    movzx eax, byte ptr [r11+rsi]
    inc esi
    test al, al
    jz dc_ok
    mov ecx, eax
    and ecx, 0xc0
    cmp ecx, 0xc0
    je dc_ptr
    test ecx, ecx
    jnz dc_fail
    cmp al, 63
    ja dc_fail
    movzx ecx, al
    test edi, edi
    jz dc_copy
    cmp edi, 250
    ja dc_fail
    mov byte ptr [r9+rdi+8], '.'
    inc edi
dc_copy:
    test ecx, ecx
    jz dc_loop
    cmp esi, r10d
    jae dc_fail
    cmp edi, 250
    ja dc_fail
    movzx eax, byte ptr [r11+rsi]
    mov [r9+rdi+8], al
    inc esi
    inc edi
    dec ecx
    jmp dc_copy
dc_ptr:
    cmp esi, r10d
    jae dc_fail
    movzx ecx, byte ptr [r11+rsi]
    inc esi
    and eax, 0x3f
    shl eax, 8
    or eax, ecx
    mov esi, eax
    inc dword ptr [rbp-0x24]
    cmp dword ptr [rbp-0x24], 16
    ja dc_fail
    jmp dc_loop
dc_ok:
    test edi, edi
    jz dc_fail
    cmp edi, 253
    ja dc_fail
    mov [r9], rdi
    mov byte ptr [r9+rdi+8], 0
    mov rax, r9
    ret
dc_fail:
    xor eax, eax
    ret

# rsi and rdi are texts. eax=1 if equal.
eq_text:
    mov rax, [rsi]
    cmp rax, [rdi]
    jne eq_no
    xor ecx, ecx
eq_b:
    cmp rcx, rax
    jae eq_yes
    movzx edx, byte ptr [rsi+rcx+8]
    cmp dl, byte ptr [rdi+rcx+8]
    jne eq_no
    inc rcx
    jmp eq_b
eq_yes:
    mov eax, 1
    ret
eq_no:
    xor eax, eax
    ret

decide:
    cmp dword ptr [rbp-0x58], 3
    je dns_nx
decide_retry:
    cmp dword ptr [rbp-0x58], 0
    jne end_qtype
    inc dword ptr [rbp-0x64]
    cmp dword ptr [rbp-0x64], 2
    jb blob_id
end_qtype:
    cmp dword ptr [rbp-0x60], 1
    jne finish
    mov dword ptr [rbp-0x60], 28
    mov dword ptr [rbp-0x64], 0
    jmp blob_id
finish:
    mov rdx, [r13-8]
    test rdx, rdx
    jz blob_fail
    mov rax, [rdx]
    test rax, rax
    jz follow
    mov eax, 1
    jmp blob_ok
follow:
    cmp qword ptr [rbp-0x70], 0
    je blob_fail
    mov rsi, [rbp-0x70]
    mov rdi, [rbp-8]
    call eq_text
    test eax, eax
    jnz blob_fail
    mov dword ptr [rbp-0x2c], 0
seen_loop:
    cmp dword ptr [rbp-0x2c], 4
    jge seen_ok
    mov ecx, [rbp-0x2c]
    mov rax, [rbp+rcx*8-0x90]
    test rax, rax
    jz seen_next
    mov rdi, rax
    mov rsi, [rbp-0x70]
    call eq_text
    test eax, eax
    jnz blob_fail
seen_next:
    inc dword ptr [rbp-0x2c]
    jmp seen_loop
seen_ok:
    mov eax, dword ptr [rbp-0x68]
    cmp eax, 4
    jge blob_fail
    mov ecx, eax
    mov rdi, [rbp-8]
    mov qword ptr [rbp+rcx*8-0x90], rdi
    inc dword ptr [rbp-0x68]
    mov rax, [rbp-0x70]
    mov [rbp-8], rax
    xor eax, eax
    mov [rbp-0x70], rax
    mov dword ptr [rbp-0x60], 1
    mov dword ptr [rbp-0x64], 0
    jmp blob_id

dns_nx:
    lea rcx, [rip+msg_nx]
    call rt_fail
    jmp blob_fail
