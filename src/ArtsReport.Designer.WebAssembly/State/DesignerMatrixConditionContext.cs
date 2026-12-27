using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>矩阵正文角色条件的编辑身份，不含业务行或样例；路径和引用共同验证，不能用动态输出位置替代。</summary>
/// <param name="Matrix">实际画布矩阵。</param>
/// <param name="Cell">实际外观角色源格。</param>
/// <param name="Row">源格所属外观行原型；防止替换行后旧父回执仍借共享源格。</param>
/// <param name="Property">源角色属性路径，例如Appearance/Detail/Detail。</param>
public sealed record DesignerMatrixConditionContext(MatrixObject Matrix, TableCell Cell, MatrixRowAppearance Row, string Property);
