/* The target receives EAX only, no stack args. Deliberately vary stack alignment. */
.text
.globl _abi_call
_abi_call:
    pushl %ebp
    movl %esp,%ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    subl $16,%esp
    movl 16(%ebp),%ecx
    andl $7,%ecx
    shll $2,%ecx
    subl %ecx,%esp
    movl %esp,-16(%ebp)
    movl $0x13579bdf,%ebx
    movl $0x2468ace0,%esi
    movl $0x11223344,%edi
    movl 12(%ebp),%eax
    movl $0xfedcba98,%edx
    movl $0x76543210,%ecx
    call *8(%ebp)
    xorl %eax,%eax
    cmpl %esp,-16(%ebp)
    je 1f
    orl $1,%eax
1:  cmpl $0x13579bdf,%ebx
    je 2f
    orl $2,%eax
2:  cmpl $0x2468ace0,%esi
    je 3f
    orl $4,%eax
3:  cmpl $0x11223344,%edi
    je 4f
    orl $8,%eax
4:  leal -12(%ebp),%esp
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret
